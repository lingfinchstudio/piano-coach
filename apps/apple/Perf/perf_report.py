"""Summarise the Apple performance benchmark (PerfBenchmarkUITests) as a Markdown table.

The app writes one JSON-lines file per device and score (`<device>-<score>.jsonl`, see App/PerfProbe.swift); the
test writes the spans in which it only waited (`<device>-<score>.quiet`). XCTest's accessibility queries run on the
app's main thread, so the main-thread budget holds only stalls that start in those spans; the longest of all is
shown too. This prints a table for the CI step summary and writes the numbers as JSON. Budgets are shown against each number; with
`--enforce` a missed budget fails the run.

Usage: perf_report.py DIR [--json OUT] [--enforce]
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path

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


def percentile(values: list[float], fraction: float) -> float | None:
    if not values:
        return None
    ordered = sorted(values)
    index = min(len(ordered) - 1, max(0, math.ceil(fraction * len(ordered)) - 1))
    return ordered[index]


def summarise(path: Path) -> dict:
    records = [
        json.loads(line)
        for line in path.read_text(encoding="utf-8").splitlines()
        if line.strip()
    ]

    def values(metric: str) -> list[float]:
        return [r["ms"] for r in records if r.get("metric") == metric]

    phases = [r for r in records if r.get("metric") == "phase"]
    engine = [r for r in records if r.get("metric") == "engine"]
    load = next((r for r in engine if r.get("kind") == "load"), {})
    relayouts = [
        r.get("layoutMs", 0) + r.get("renderMs", 0)
        for r in engine
        if r.get("kind") == "relayout"
    ]
    scroll = [p["maxStallMs"] for p in phases if p["phase"] == "scroll"]
    notes = values("noteFeedback")
    opens, zooms, cold, demo = (
        values("open"),
        values("zoom"),
        values("coldStart"),
        values("demoStart"),
    )
    quiet_path = path.with_suffix(".quiet")
    quiet = []
    if quiet_path.exists():
        quiet = [
            json.loads(line)
            for line in quiet_path.read_text(encoding="utf-8").splitlines()
            if line.strip()
        ]
    stalls = [r for r in records if r.get("metric") == "stall"]

    def in_quiet(stall: dict) -> bool:
        start = stall["t"] - stall["ms"] / 1000
        return any(q["from"] <= start <= q["to"] for q in quiet)

    app_stalls = [s for s in stalls if in_quiet(s)]
    # The first screen's own start is the cold start, measured on its own.
    after_launch = [p["maxStallMs"] for p in phases if p["phase"] != "launch"]
    return {
        "coldStartMs": cold[0] if cold else None,
        "openMs": opens[0] if opens else None,
        "engine": {k: v for k, v in load.items() if k.endswith("Ms") or k == "pages"},
        "zoomMs": max(zooms, default=None),
        "relayoutMs": max(relayouts, default=None),
        "pageTurnStallMs": max(scroll, default=None),
        "demoStartMs": demo[0] if demo else None,
        "notes": len(notes),
        "noteP50Ms": percentile(notes, 0.5),
        "noteP95Ms": percentile(notes, 0.95),
        "noteMaxMs": max(notes, default=None),
        "peakMB": max((p["peakMB"] for p in phases), default=None),
        # Stalls are recorded from 50 ms: none in a quiet span means under that.
        "maxStallMs": max((s["ms"] for s in app_stalls), default=0.0)
        if quiet
        else None,
        "maxStallAnyMs": max(after_launch, default=None),
        "stalls": [{"phase": s["phase"], "ms": s["ms"]} for s in app_stalls],
    }


def fmt(value: float | None, budget: float | None = None) -> str:
    if value is None:
        return "–"
    text = f"{value:.0f}" if value >= 10 else f"{value:.1f}"
    if budget is not None:
        text += " ✅" if value <= budget else " ❌"
    return text


def table(device: str, scores: dict[str, dict], missed: list[str]) -> list[str]:
    lines = [
        f"### {device}",
        "",
        (
            "| Score | Cold start | Open | read / parse / layout / index / render (pages) | Zoom (engine) | "
            "Page-turn stall | Demo start | Note→feedback p50 / p95 / max (n) | Peak MB | Max stall (any) |"
        ),
        "|---|---|---|---|---|---|---|---|---|---|",
    ]
    for score in CORPUS + sorted(set(scores) - set(CORPUS)):
        s = scores.get(score)
        if s is None:
            lines.append(f"| {score} | missing | | | | | | | | |")
            missed.append(f"{device} {score}: no measurements")
            continue
        e = s["engine"]
        parts = " / ".join(
            fmt(e.get(k))
            for k in ("readMs", "parseMs", "layoutMs", "indexMs", "renderMs")
        )
        parts += f" ({e.get('pages', 0):.0f})" if e else ""
        notes = (
            f"{fmt(s['noteP50Ms'])} / {fmt(s['noteP95Ms'], BUDGETS['noteP95Ms'])} / "
            f"{fmt(s['noteMaxMs'])} ({s['notes']})"
        )
        lines.append(
            f"| {score} | {fmt(s['coldStartMs'])} | {fmt(s['openMs'], BUDGETS['openMs'])} | {parts} | "
            f"{fmt(s['zoomMs'], BUDGETS['zoomMs'])} ({fmt(s['relayoutMs'])}) | "
            f"{fmt(s['pageTurnStallMs'], BUDGETS['pageTurnStallMs'])} | {fmt(s['demoStartMs'])} | "
            f"{notes} | {fmt(s['peakMB'])} | {fmt(s['maxStallMs'], BUDGETS['maxStallMs'])} ({fmt(s['maxStallAnyMs'])}) |"
        )
        for key, budget in BUDGETS.items():
            value = s[key]
            if value is None:
                missed.append(f"{device} {score}: {key} not measured")
            elif value > budget:
                missed.append(f"{device} {score}: {key} {value:.0f} > {budget}")
    lines.append("")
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
            "Budgets: open < 1000 ms to the first page; zoom and page turn < 100 ms; note → feedback p95 < 20 ms; "
            "main thread never blocked > 100 ms. Simulator numbers on a shared CI runner: compare runs, not devices."
        ),
        "",
    ]
    missed: list[str] = []
    for device, scores in results.items():
        lines += table(device, scores, missed)
    if not results:
        lines.append("No measurements were written.")
        missed.append("no measurements")
    if missed:
        lines += ["Over budget or missing:", ""] + [f"- {m}" for m in missed] + [""]

    print("\n".join(lines))
    if args.json:
        args.json.write_text(
            json.dumps(results, indent=2, sort_keys=True), encoding="utf-8"
        )
    return 1 if args.enforce and missed else 0


if __name__ == "__main__":
    sys.exit(main())
