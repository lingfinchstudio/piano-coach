"""Summarise the Apple performance benchmark (PerfBenchmarkUITests) as a Markdown table.

The app writes one JSON-lines file per device and score (`<device>-<score>.jsonl`, see App/PerfProbe.swift); the
test writes the spans in which it only waited (`<device>-<score>.quiet`). XCTest's accessibility queries run on the
app's main thread, so the main-thread budget holds only stalls that start in those spans; the longest of all is
shown too. This prints a table for the CI step summary and writes the numbers as JSON.

A measurement that is absent, timed out, not a finite number, or (for notes) not accounted for is invalid: it shows
as "invalid", never as 0 or a blank, and is listed apart from valid results over budget. So is a device or score of
the corpus with no records. A note's p95 is over the notes that arrived and were shown inside one quiet span, and
needs at least MIN_CLEAN_NOTES of them; every note is still accounted for. With `--enforce` either fails the run.

Usage: perf_report.py DIR [--json OUT] [--enforce]
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path

DEVICES = ["iPhone", "iPad"]
CORPUS = [
    "c-major-scale",
    "fur-elise",
    "chopin-nocturne-op9-no2",
    "debussy-clair-de-lune",
    "beethoven-moonlight-3",
]

# Milliseconds; peak memory is reported, not budgeted.
BUDGETS = {
    "openMs": 1000,
    "zoomMs": 100,
    "pageTurnStallMs": 100,
    "noteP95Ms": 20,
    "maxStallMs": 100,
}
# Clean notes (arrived and shown while the test only waited) a score needs for its note p95 to count.
MIN_CLEAN_NOTES = 40
# The parts of a note's time (App/PerfProbe.swift `noteParts`), in order; they add up to its `ms`.
NOTE_PARTS = ["hopMs", "gradeMs", "updateMs", "presentMs"]


def percentile(values: list[float], fraction: float) -> float | None:
    if not values:
        return None
    ordered = sorted(values)
    index = min(len(ordered) - 1, max(0, math.ceil(fraction * len(ordered)) - 1))
    return ordered[index]


def is_time(value: object) -> bool:
    return (
        isinstance(value, (int, float))
        and not isinstance(value, bool)
        and math.isfinite(value)
        and value >= 0
    )


def read_lines(path: Path) -> list[dict]:
    if not path.exists():
        return []
    return [
        json.loads(line)
        for line in path.read_text(encoding="utf-8").splitlines()
        if line.strip()
    ]


def summarise(path: Path) -> dict:
    """The numbers of one score on one device, with `invalid`: why any of them cannot be trusted."""
    records = read_lines(path)
    quiet = read_lines(path.with_suffix(".quiet"))
    invalid: list[str] = [
        f"timed out waiting for {q['timeout']}" for q in quiet if "timeout" in q
    ]
    out: dict = {}

    def times(
        metric: str, field: str = "ms", rows: list[dict] | None = None
    ) -> list[float]:
        rows = (
            [r for r in records if r.get("metric") == metric] if rows is None else rows
        )
        good = [r[field] for r in rows if is_time(r.get(field))]
        if len(good) < len(rows):
            invalid.append(f"{metric}: {len(rows) - len(good)} not a finite time")
        return good

    def one(key: str, values: list[float], expected: int = 1, pick=max) -> None:
        if len(values) < expected:
            invalid.append(f"{key}: {len(values)} of {expected} measured")
            out[key] = None
        else:
            out[key] = pick(values)

    phases = [r for r in records if r.get("metric") == "phase"]
    engine = [r for r in records if r.get("metric") == "engine"]
    loads = [r for r in engine if r.get("kind") == "load"]
    one("coldStartMs", times("coldStart"), pick=lambda v: v[0])
    one("openMs", times("open"), pick=lambda v: v[0])
    one("zoomMs", times("zoom"), expected=2)
    out["engine"] = {}
    if loads:
        for key in ("readMs", "parseMs", "layoutMs", "indexMs", "renderMs", "pages"):
            value = loads[0].get(key)
            if is_time(value):
                out["engine"][key] = value
            else:
                invalid.append(f"engine load {key}: {value!r}")
                out["engine"][key] = None
    else:
        invalid.append("engine load: not measured")
    relayouts = [r for r in engine if r.get("kind") == "relayout"]
    one(
        "relayoutMs",
        [
            a + b
            for a, b in zip(
                times("relayout", "layoutMs", relayouts),
                times("relayout", "renderMs", relayouts),
            )
        ],
        expected=2,
    )
    one(
        "pageTurnStallMs",
        times("phase", "maxStallMs", [p for p in phases if p.get("phase") == "scroll"]),
    )
    one("demoStartMs", times("demoStart"), pick=lambda v: v[0])
    one("peakMB", times("phase", "peakMB", phases))

    # Every note-on is timed to the frame that shows it, missing, or excluded with a reason; any other is invalid.
    def notes_of(metric: str) -> list[dict]:
        return [r for r in records if r.get("metric") == metric]

    def note_id(record: dict) -> int | None:
        value = record.get("note")
        return value if isinstance(value, int) and not isinstance(value, bool) else None

    arrivals = notes_of("noteArrived")
    arrived = {note_id(r) for r in arrivals} - {None}
    if len(arrived) < len(arrivals):
        invalid.append(
            f"note feedback: {len(arrivals) - len(arrived)} of {len(arrivals)} arrivals without a unique note id"
        )
    timed = notes_of("noteFeedback")
    missing = notes_of("noteFeedbackMissing")
    excluded = notes_of("noteFeedbackExcluded")
    # Exactly one outcome per arrived note: an outcome for no arrival, a second outcome, or one without a note
    # id would let a note count twice (or a stray one count at all) in the percentiles.
    outcomes: dict[int, int] = {}
    strays = 0
    for record in timed + missing + excluded:
        note = note_id(record)
        if note is None or note not in arrived:
            strays += 1
        else:
            outcomes[note] = outcomes.get(note, 0) + 1
    if strays:
        invalid.append(f"note feedback: {strays} outcomes for no arrived note")
    repeated = sum(1 for count in outcomes.values() if count > 1)
    if repeated:
        invalid.append(
            f"note feedback: {repeated} of {len(arrived)} notes with more than one outcome"
        )
    feedback = times("noteFeedback", rows=timed)
    accounted = set(outcomes)

    # XCTest's accessibility queries run on the app's main thread, so a note is held to the budget only if it
    # arrived and was shown while the test merely waited (in one quiet span). The others are still counted.
    def within_quiet(start: object, end: object) -> bool:
        return (
            is_time(start)
            and is_time(end)
            and any(q["from"] <= start and end <= q["to"] for q in quiet)
        )

    arrived_at = {note_id(r): r.get("t") for r in arrivals}
    clean_rows = [
        r
        for r in timed
        if is_time(r.get("ms")) and within_quiet(arrived_at.get(note_id(r)), r.get("t"))
    ]
    clean = [r["ms"] for r in clean_rows]
    out.update(
        notes=len(feedback),
        notesClean=len(clean),
        notesCoalesced=sum(1 for r in timed if r.get("coalesced") is True),
        notesMissing=len(missing),
        notesExcluded=len(excluded),
        noteP50Ms=percentile(clean, 0.5),
        noteP95Ms=percentile(clean, 0.95),
        noteMaxMs=max(clean, default=None),
        noteAllP95Ms=percentile(feedback, 0.95),
        noteAllMaxMs=max(feedback, default=None),
        noteParts={
            part: percentile(
                [r[part] for r in clean_rows if is_time(r.get(part))], 0.95
            )
            for part in NOTE_PARTS
        },
    )
    if not feedback:
        invalid.append("note feedback: no note timed")
    if len(clean) < MIN_CLEAN_NOTES:
        invalid.append(
            f"note feedback: {len(clean)} of at least {MIN_CLEAN_NOTES} notes timed while the test only waited"
        )
        out["noteP50Ms"] = out["noteP95Ms"] = out["noteMaxMs"] = None
    if missing:
        reasons = sorted({r.get("reason", "?") for r in missing})
        invalid.append(
            f"note feedback: {len(missing)} of {len(arrived)} notes never shown ({', '.join(reasons)})"
        )
    if arrived - accounted:
        invalid.append(
            f"note feedback: {len(arrived - accounted)} of {len(arrived)} notes unaccounted for"
        )

    # Main-thread stalls: only those that start while the test merely waited are the app's own.
    def in_quiet(stall: dict) -> bool:
        start = stall["t"] - stall["ms"] / 1000
        return any(q["from"] <= start <= q["to"] for q in quiet)

    stalls = [r for r in records if r.get("metric") == "stall"]
    if any(not is_time(r.get("ms")) or not is_time(r.get("t")) for r in stalls):
        invalid.append("stall: not a finite time")
        stalls = [r for r in stalls if is_time(r.get("ms")) and is_time(r.get("t"))]
    app_stalls = [s for s in stalls if in_quiet(s)]
    if quiet:
        # Stalls are recorded from 50 ms: none in a quiet span means under that, so 0 stands for "< 50".
        out["maxStallMs"] = max((s["ms"] for s in app_stalls), default=0.0)
    else:
        out["maxStallMs"] = None
        invalid.append("maxStallMs: no quiet span to measure in")
    out["maxStallAnyMs"] = max(
        (
            p["maxStallMs"]
            for p in phases
            if p.get("phase") != "launch" and is_time(p.get("maxStallMs"))
        ),
        default=None,
    )
    out["stalls"] = [{"phase": s.get("phase"), "ms": s["ms"]} for s in app_stalls]
    out["invalid"] = invalid
    return out


def fmt(value: float | None, budget: float | None = None) -> str:
    if value is None:
        return "invalid"
    text = f"{value:.0f}" if value >= 10 else f"{value:.1f}"
    if budget is not None:
        text += " ✅" if value <= budget else " ❌"
    return text


def table(
    device: str, scores: dict[str, dict], over: list[str], invalid: list[str]
) -> list[str]:
    lines = [
        f"### {device}",
        "",
        (
            "| Score | Cold start (to first appear) | Open | read / parse / layout / index / render (pages) | Zoom (engine) | "
            "Page turn (longest main-thread stall while scrolling) | Demo start | Note→feedback p50 / p95 / max "
            "(clean of timed, missing, excluded; all notes) | Note parts p95: hop / grade / update / present | Peak MB | "
            "Max stall (any) |"
        ),
        "|---|---|---|---|---|---|---|---|---|---|---|",
    ]
    for score in CORPUS + sorted(set(scores) - set(CORPUS)):
        s = scores.get(score)
        if s is None:
            lines.append(f"| {score} | invalid: no records | | | | | | | | | |")
            invalid.append(f"{device} {score}: no records")
            continue
        e = s["engine"]
        parts = " / ".join(
            fmt(e.get(k))
            for k in ("readMs", "parseMs", "layoutMs", "indexMs", "renderMs")
        )
        parts += f" ({fmt(e.get('pages'))})"
        notes = (
            f"{fmt(s['noteP50Ms'])} / {fmt(s['noteP95Ms'], BUDGETS['noteP95Ms'])} / {fmt(s['noteMaxMs'])} "
            f"({s['notesClean']} clean of {s['notes']}, {s['notesMissing']}, {s['notesExcluded']}; "
            f"all p95 {fmt(s['noteAllP95Ms'])}, max {fmt(s['noteAllMaxMs'])})"
        )
        parts_p95 = " / ".join(fmt(s["noteParts"].get(p)) for p in NOTE_PARTS)
        lines.append(
            f"| {score} | {fmt(s['coldStartMs'])} | {fmt(s['openMs'], BUDGETS['openMs'])} | {parts} | "
            f"{fmt(s['zoomMs'], BUDGETS['zoomMs'])} ({fmt(s['relayoutMs'])}) | "
            f"{fmt(s['pageTurnStallMs'], BUDGETS['pageTurnStallMs'])} | {fmt(s['demoStartMs'])} | "
            f"{notes} | {parts_p95} | {fmt(s['peakMB'])} | "
            f"{fmt(s['maxStallMs'], BUDGETS['maxStallMs'])} ({fmt(s['maxStallAnyMs'])}) |"
        )
        invalid += [f"{device} {score}: {reason}" for reason in s["invalid"]]
        for key, budget in BUDGETS.items():
            value = s[key]
            if value is not None and value > budget:
                over.append(f"{device} {score}: {key} {value:.0f} > {budget}")
    lines.append("")
    clean = sum(s["notesClean"] for s in scores.values())
    lines += [f"Clean notes timed on {device}: {clean}", ""]
    worst = sorted(
        ((score, st) for score, s in scores.items() for st in s["stalls"]),
        key=lambda item: -item[1]["ms"],
    )[:8]
    if worst:
        stalls = ", ".join(
            f"{score} {st['phase']} {st['ms']:.0f} ms" for score, st in worst
        )
        lines += [
            f"Longest main-thread stalls while the test only waited: {stalls}",
            "",
        ]
    return lines


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("dir", type=Path)
    parser.add_argument("--json", type=Path)
    parser.add_argument("--enforce", action="store_true")
    args = parser.parse_args()

    results: dict[str, dict[str, dict]] = {}
    for path in sorted(args.dir.glob("*.jsonl")):
        device, _, score = path.stem.partition("-")
        results.setdefault(device, {})[score] = summarise(path)

    lines = [
        "## Apple performance benchmark (iOS Simulator, Release)",
        "",
        (
            "Budgets: open < 1000 ms to the first page drawn; zoom (to its first page drawn) and page turn < 100 ms; "
            f"note → the frame showing that note p95 < 20 ms, over at least {MIN_CLEAN_NOTES} clean notes (arrived and "
            "shown while the test only waited); main thread never blocked > 100 ms. Drawn = the first "
            "display refresh after that frame (a display-link proxy, not the panel). Cold start ends when the first "
            "screen appears, not at its first presented frame. Simulator numbers on a shared CI runner: compare runs, not devices."
        ),
        "",
    ]
    over: list[str] = []
    invalid: list[str] = []
    for device in DEVICES + sorted(set(results) - set(DEVICES)):
        lines += table(device, results.get(device, {}), over, invalid)
    if invalid:
        lines += (
            ["**Invalid measurements** (not numbers to compare):", ""]
            + [f"- {m}" for m in invalid]
            + [""]
        )
    if over:
        lines += (
            ["**Over budget** (valid measurements):", ""]
            + [f"- {m}" for m in over]
            + [""]
        )

    print("\n".join(lines))
    if args.json:
        args.json.write_text(
            json.dumps(
                {"results": results, "invalid": invalid, "overBudget": over},
                indent=2,
                sort_keys=True,
            ),
            encoding="utf-8",
        )
    return 1 if args.enforce and (invalid or over) else 0


if __name__ == "__main__":
    sys.exit(main())
