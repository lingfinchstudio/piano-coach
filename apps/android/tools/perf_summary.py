"""Markdown table of the Android performance benchmark (PerfBenchmarkTest and cold_start.sh).

Usage: perf_summary.py PERF_DIR [--enforce]

Reads PERF_DIR/perf.json and PERF_DIR/coldstart.txt and prints the table, each value checked
against its budget. With --enforce a value over its budget fails (exit 1).
"""

import json
import statistics
import sys
from pathlib import Path

# (key, label, budget in ms or None, only for the heaviest pieces)
METRICS = [
    ("openLoadMs", "Open: read + Verovio layout (ms)", None),
    ("openFirstPageMs", "Open → first page drawn (ms)", 1000),
    ("openAllPagesMs", "Open → every page drawn (ms)", None),
    ("openMainBlockMs", "Open: longest UI-thread block (ms)", 100),
    ("pageTurnMs", "Page turn (ms)", 100),
    ("pageTurnMainBlockMs", "Page turn: longest UI-thread block (ms)", 100),
    ("zoomFirstPageMs", "Zoom → first page drawn (ms)", 100),
    ("zoomAllPagesMs", "Zoom → every page drawn (ms)", None),
    ("zoomMainBlockMs", "Zoom: longest UI-thread block (ms)", 100),
    ("demoStartMs", "Demo start → first note (ms)", None),
    ("demoMainBlockMs", "Demo: longest UI-thread block (ms)", 100),
    ("feedbackStateMedianMs", "Note → cursor moves, median (ms)", 20),
    ("feedbackStateMaxMs", "Note → cursor moves, max (ms)", None),
    ("feedbackScreenMedianMs", "Note → highlight ready, median (ms)", 20),
    ("feedbackScreenMaxMs", "Note → highlight ready, max (ms)", None),
    ("feedbackMainBlockMs", "Playing: longest UI-thread block (ms)", 100),
    ("peakPssMb", "Peak PSS (MB)", None),
    ("peakNativeHeapMb", "Peak native heap (MB)", None),
    ("peakJavaHeapMb", "Peak Java heap (MB)", None),
]


def cell(value, budget):
    if value is None:
        return "–", False
    text = f"{value:.0f}" if value >= 10 else f"{value:.1f}"
    if budget is None:
        return text, False
    over = value > budget
    return (f"**{text}** ❌" if over else f"{text} ✅"), over


def main(argv):
    folder = Path(argv[1])
    enforce = "--enforce" in argv
    report = json.loads((folder / "perf.json").read_text())
    scores = report["scores"]
    lines = [
        "## Android performance",
        "",
        f"Device: {report['device']}",
        "",
        "| Metric | Budget | "
        + " | ".join(f"{s['id']} ({s['size']})" for s in scores)
        + " |",
        "|---|---|" + "---|" * len(scores),
        "| Pages | | " + " | ".join(str(s.get("pages", "–")) for s in scores) + " |",
    ]
    failures = []
    for key, label, budget in METRICS:
        row = []
        for s in scores:
            text, over = cell(s.get(key), budget)
            row.append(text)
            if over:
                failures.append(f"{s['id']}: {label} = {s[key]:.0f} > {budget}")
        limit = f"< {budget}" if budget else ""
        lines.append(f"| {label} | {limit} | " + " | ".join(row) + " |")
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
    print("\n".join(lines))
    if failures:
        print("\nOver budget:\n" + "\n".join(f"- {f}" for f in failures))
    return 1 if enforce and failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
