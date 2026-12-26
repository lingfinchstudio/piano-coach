"""Markdown table of the Android performance benchmark (PerfBenchmarkTest and cold_start.sh).

Usage: perf_summary.py PERF_DIR [--enforce]

Reads PERF_DIR/perf.json and PERF_DIR/coldstart.txt and prints the table, each value checked
against its budget. When the benchmark measured several rounds, each time is the median of them
and the spread of the slowest paths is shown. Exit codes:
  2  the data is invalid or incomplete (no perf.json, empty corpus, a budgeted metric missing or
     not a finite number, fewer samples than requested, fewer than MIN_NOTES notes
     played, a round count that is not a positive whole number, a repeated time
     without one finite value per round, a stage table that is not a mapping).
     Always, with or without --enforce.
  1  a value is over its budget, only with --enforce.
  0  otherwise; without --enforce an over-budget value is reported but does not fail.

The endpoints are what the benchmark can observe, not the photons or the sound:
"ring drawn" is when a frame's Canvas records the drawing of the ring around the next
note (the feedback a player sees first), before that frame is rendered and presented;
"picture ready" is when the page's Picture (with the highlight) is recorded, and drawn into its
GPU bitmap when pages are drawn as bitmaps, and handed to Compose, before the Canvas draws it; "highlight set" is the UI state with the first
demo note, before any audio output is confirmed. The note times are pooled over every
round, so a p95 is of at least MIN_NOTES notes.
"""

import json
import math
import statistics
import sys
from pathlib import Path

# (key, label, budget in ms or None). A metric with a budget is required for every score.
METRICS = [
    ("openLoadMs", "Open: read + Verovio layout (ms)", None),
    ("openFirstPageMs", "Open → first page picture ready (ms)", 1000),
    ("openNearPagesMs", "Open → pages near the view picture ready (ms)", None),
    ("openMainBlockMs", "Open: longest UI-thread block (ms)", 100),
    (
        "openWarmFirstPageMs",
        "Open again, pages kept → first page picture ready (ms)",
        None,
    ),
    ("openWarmMainBlockMs", "Open again: longest UI-thread block (ms)", 100),
    ("pageTurnMs", "Page turn (ms)", 100),
    ("pageTurnMainBlockMs", "Page turn: longest UI-thread block (ms)", 100),
    ("zoomShownMs", "Zoom → score shown at the zoom, scaled (ms)", 100),
    ("zoomFirstPageMs", "Zoom → first page engraved again, picture ready (ms)", None),
    ("zoomNearPagesMs", "Zoom → pages near the view picture ready (ms)", None),
    ("zoomMainBlockMs", "Zoom: longest UI-thread block (ms)", 100),
    ("demoStartMs", "Demo: tap → first note highlight set (ms)", None),
    ("demoMainBlockMs", "Demo: longest UI-thread block (ms)", 100),
    ("feedbackStateMedianMs", "Note → cursor moves, median (ms)", None),
    ("feedbackStateP95Ms", "Note → cursor moves, p95 (ms)", 20),
    ("feedbackStateMaxMs", "Note → cursor moves, max (ms)", None),
    (
        "feedbackDrawnMedianMs",
        "Note → ring around the next note drawn, median (ms)",
        None,
    ),
    ("feedbackDrawnP95Ms", "Note → ring around the next note drawn, p95 (ms)", 20),
    ("feedbackDrawnMaxMs", "Note → ring around the next note drawn, max (ms)", None),
    (
        "feedbackToFrameP95Ms",
        "Ring drawn, split: note → start of the frame that drew it, p95 (ms)",
        None,
    ),
    (
        "feedbackFrameWorkP95Ms",
        "Ring drawn, split: frame start → ring recorded, p95 (ms)",
        None,
    ),
    (
        "feedbackScreenMedianMs",
        "Note → next note re-coloured, picture ready, median (ms)",
        None,
    ),
    (
        "feedbackScreenP95Ms",
        "Note → next note re-coloured, picture ready, p95 (ms)",
        None,
    ),
    (
        "feedbackScreenMaxMs",
        "Note → next note re-coloured, picture ready, max (ms)",
        None,
    ),
    ("feedbackMainBlockMs", "Playing: longest UI-thread block (ms)", 100),
    ("peakPssMb", "Peak PSS (MB)", None),
    ("peakNativeHeapMb", "Peak native heap (MB)", None),
    ("peakJavaHeapMb", "Peak Java heap (MB)", None),
]

# (samples taken, samples expected): every requested sample must have been observed.
SAMPLES = [
    ("feedbackEvents", "feedbackRequested"),
    ("feedbackScreenSamples", "feedbackScreenExpected"),
    ("feedbackDrawnSamples", "feedbackScreenExpected"),
]

# Notes played per score over all rounds: with fewer, a p95 is only the slowest note.
MIN_NOTES = 50


def finite(value):
    return (
        isinstance(value, (int, float))
        and not isinstance(value, bool)
        and math.isfinite(value)
    )


def repeated(key):
    """Times measured in every round, the notes too; memory is the peak of them."""
    return key.endswith("Ms") and not key.startswith("peak")


def round_problems(s, rounds):
    """Each repeated time of a several-round score must have one finite value per round."""
    runs = s.get("runs")
    if runs is None and rounds == 1:
        return []
    if not isinstance(runs, dict):
        return [f"runs = {runs!r} for {rounds} rounds"]
    found = []
    for key, label, _ in METRICS:
        if not repeated(key) or (key not in s and key not in SPREAD):
            continue
        xs = runs.get(key)
        if not isinstance(xs, list) or len(xs) != rounds:
            found.append(f"{label}: {xs!r} for {rounds} rounds")
        elif not all(finite(x) for x in xs):
            found.append(f"{label}: a round is not a finite number ({xs!r})")
    return found


def problems(report):
    """Why the data cannot be trusted; empty when it is complete."""
    scores = report.get("scores") if isinstance(report, dict) else None
    if not isinstance(scores, list) or not scores:
        return ["no scores measured (empty corpus)"]
    found = []
    for i, s in enumerate(scores):
        if not isinstance(s, dict):
            found.append(f"score {i}: not an object")
            continue
        name = s.get("id", f"score {i}")
        rounds = s.get("rounds", 1)
        if not finite(rounds) or rounds < 1 or rounds != int(rounds):
            found.append(f"{name}: rounds = {rounds!r}")
        else:
            found += [f"{name}: {p}" for p in round_problems(s, int(rounds))]
        for key, label, budget in METRICS:
            if key not in s:
                if budget is not None:
                    found.append(f"{name}: {label} missing")
            elif not finite(s[key]):
                found.append(f"{name}: {label} is not a finite number ({s[key]!r})")
        for key, _ in STAGES:
            if key in s and not isinstance(s[key], dict):
                found.append(f"{name}: {key} = {s[key]!r} is not a mapping")
        notes = s.get("feedbackRequested")
        if finite(notes) and notes < MIN_NOTES:
            found.append(f"{name}: {notes!r} notes played, fewer than {MIN_NOTES}")
        for taken, expected in SAMPLES:
            got, want = s.get(taken), s.get(expected)
            if not (finite(got) and finite(want)) or want < 1 or got < want:
                found.append(f"{name}: {taken} = {got!r} of {expected} = {want!r}")
    return found


def cell(value, budget):
    if value is None:
        return "–", False
    if not finite(value):
        return "invalid", False
    text = f"{value:.0f}" if value >= 10 else f"{value:.1f}"
    if budget is None:
        return text, False
    over = value > budget
    return (f"**{text}** ❌" if over else f"{text} ✅"), over


# Times whose spread across rounds is shown: the slowest paths.
SPREAD = [
    "openLoadMs",
    "openFirstPageMs",
    "openWarmFirstPageMs",
    "zoomShownMs",
    "pageTurnMs",
    "zoomFirstPageMs",
    "feedbackDrawnP95Ms",
    "feedbackDrawnMaxMs",
]

# (key, title) of the per-stage time tables.
STAGES = [
    ("openStages", "Open"),
    ("openWarmStages", "Open again, pages kept"),
    ("pageTurnStages", "Page turns (three)"),
    ("zoomStages", "Zoom in and back"),
]

# Times compared between the shipped way and the baseline of an "ab" section.
AB = [
    "openFirstPageMs",
    "openMainBlockMs",
    "pageTurnMs",
    "pageTurnMainBlockMs",
    "zoomFirstPageMs",
    "zoomMainBlockMs",
    "demoMainBlockMs",
]


def ab_cell(s, key):
    """A score's median and fastest–slowest round of [key], or "–"/"invalid"."""
    if not isinstance(s, dict) or key not in s:
        return "–"
    if not finite(s[key]):
        return "invalid"
    text = f"{s[key]:.0f}"
    runs = s.get("runs")
    xs = runs.get(key) if isinstance(runs, dict) else None
    if isinstance(xs, list) and xs and all(finite(x) for x in xs):
        text += f" ({min(xs):.0f}–{max(xs):.0f})"
    return text


def ab_table(report, scores):
    """The shipped way against a baseline measured in the same rounds on the same runner (report["ab"])."""
    ab = report.get("ab") if isinstance(report, dict) else None
    if ab is None:
        return []
    other = ab.get("scores") if isinstance(ab, dict) else None
    if not isinstance(other, list):
        return ["", f"**A/B:** invalid section ({ab!r:.80})."]
    by_id = {score_id(s): s for s in other if isinstance(s, dict)}
    labels = {key: label for key, label, _ in METRICS}
    shipped, baseline = (str(ab.get(k, "?")) for k in ("shipped", "baseline"))
    lines = [
        "",
        f"A/B of {ab.get('variable', '?')}, the same rounds interleaved on this runner: "
        f"{shipped} (shipped, the table above) / {baseline}; median (fastest–slowest round), ms:",
        "",
        "| Metric | " + " | ".join(score_id(s) for s in scores) + " |",
        "|---|" + "---|" * len(scores),
    ]
    for key in AB:
        row = [
            f"{ab_cell(s, key)} / {ab_cell(by_id.get(score_id(s)), key)}"
            for s in scores
        ]
        lines.append(f"| {labels.get(key, key)} | " + " | ".join(row) + " |")
    return lines


def score_id(s):
    return str(s.get("id", "?"))


def spread_cell(s, key):
    """Fastest–slowest round, or "invalid" when a round is missing (problems() says why)."""
    runs = s.get("runs")
    if runs is None:
        return "–"
    xs = runs.get(key) if isinstance(runs, dict) else None
    if not isinstance(xs, list) or not all(finite(x) for x in xs):
        return "invalid"
    xs = [x for x in xs if finite(x)]
    return f"{min(xs):.0f}–{max(xs):.0f}" if xs else "invalid"


def spread_table(scores):
    """The fastest and slowest round of each of the SPREAD times, when there were several rounds."""
    if not any(isinstance(s.get("runs"), dict) for s in scores):
        return []
    labels = {key: label for key, label, _ in METRICS}
    lines = [
        "",
        "Spread across rounds (fastest–slowest, ms):",
        "",
        "| Metric | " + " | ".join(score_id(s) for s in scores) + " |",
        "|---|" + "---|" * len(scores),
    ]
    for key in SPREAD:
        row = [spread_cell(s, key) for s in scores]
        lines.append(f"| {labels.get(key, key)} | " + " | ".join(row) + " |")
    return lines


def stage_table(scores):
    """Where an open, a page turn and a zoom went: ms summed per stage (stages overlap across threads)."""
    lines = []
    for key, title in STAGES:
        stages = [s.get(key) for s in scores]
        names = sorted({str(n) for st in stages if isinstance(st, dict) for n in st})
        if not names:
            continue
        lines += [
            "",
            f"{title}, time per stage (ms, summed; stages overlap across threads):",
            "",
            "| Stage | " + " | ".join(score_id(s) for s in scores) + " |",
            "|---|" + "---|" * len(scores),
        ]
        for n in names:
            row = [
                cell({str(k): v for k, v in st.items()}.get(n), None)[0]
                if isinstance(st, dict)
                else ("–" if st is None else "invalid")
                for st in stages
            ]
            lines.append(f"| {n} | " + " | ".join(row) + " |")
    return lines


def main(argv):
    folder = Path(argv[1])
    enforce = "--enforce" in argv
    try:
        report = json.loads((folder / "perf.json").read_text())
    except (OSError, ValueError) as e:
        print(
            f"## Android performance\n\n**Incomplete data:** cannot read perf.json ({e})."
        )
        return 2
    invalid = problems(report)
    scores = (
        [s for s in report.get("scores") or [] if isinstance(s, dict)]
        if isinstance(report, dict)
        else []
    )
    lines = [
        "## Android performance",
        "",
        f"Device: {report.get('device', '?') if isinstance(report, dict) else '?'}"
        f" · build: {report.get('build', 'debug') if isinstance(report, dict) else '?'}",
        "",
        "| Metric | Budget | "
        + " | ".join(f"{s.get('id', '?')} ({s.get('size', '?')})" for s in scores)
        + " |",
        "|---|---|" + "---|" * len(scores),
        "| Pages | | " + " | ".join(str(s.get("pages", "–")) for s in scores) + " |",
        "| Pages near the view | | "
        + " | ".join(str(s.get("nearPages", "–")) for s in scores)
        + " |",
    ]
    failures = []
    for key, label, budget in METRICS:
        row = []
        for s in scores:
            text, over = cell(s.get(key), budget)
            row.append(text)
            if over:
                failures.append(
                    f"{s.get('id', '?')}: {label} = {s[key]:.0f} > {budget}"
                )
        limit = f"< {budget}" if budget else ""
        lines.append(f"| {label} | {limit} | " + " | ".join(row) + " |")
    lines += [
        "",
        "Picture ready: the page's Picture with the highlight is recorded, before the Canvas draws it. "
        "Highlight set: the UI state, before any audio output is confirmed. "
        "Pages near the view: those on screen and a screen above and below; only they are drawn.",
    ]
    rounds = sorted({s.get("rounds", 1) for s in scores if finite(s.get("rounds", 1))})
    if rounds and rounds != [1]:
        counts = [s.get("feedbackRequested") for s in scores]
        notes = "/".join(sorted({f"{n:.0f}" for n in counts if finite(n)}))
        lines += [
            "",
            f"Times are the median of {'/'.join(f'{r:.0f}' for r in rounds)} rounds; "
            "memory is the peak of them. The note rows are of every round's notes "
            f"together ({notes or '?'} per score); their spread is of each round's.",
        ]
    lines += spread_table(scores)
    lines += ab_table(report, scores)
    cold = folder / "coldstart.txt"
    if cold.exists():
        times = [int(x) for x in cold.read_text().split() if x.strip().isdigit()]
        if times:
            rest = times[1:] or times
            lines += [
                "",
                f"Cold start (`am start -W` TotalTime): first launch {times[0]} ms, "
                f"then median {statistics.median(rest):.0f} ms of {len(rest)}.",
            ]
    lines += stage_table(scores)
    print("\n".join(lines))
    if invalid:
        print(
            "\n**Incomplete data** (the run is not a valid measurement):\n"
            + "\n".join(f"- {p}" for p in invalid)
        )
    if failures:
        print("\nOver budget:\n" + "\n".join(f"- {f}" for f in failures))
    if invalid:
        return 2
    return 1 if enforce and failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
