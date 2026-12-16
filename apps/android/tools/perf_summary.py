"""Markdown table of the Android performance benchmark (PerfBenchmarkTest and cold_start.sh).

Usage: perf_summary.py PERF_DIR [--enforce]

Reads PERF_DIR/perf.json and PERF_DIR/coldstart.txt and prints the table, each value checked
against its budget. When the benchmark measured several rounds, each time is the median of them
and the spread of the slowest paths is shown. Exit codes:
  2  the data is invalid or incomplete (no perf.json, empty corpus, a budgeted metric missing or
     not a finite number, fewer samples than requested, a round count that is not a positive
     whole number, a repeated time without one finite value per round, a stage table that is not
     a mapping). Always, with or without --enforce.
  1  a value is over its budget, only with --enforce.
  0  otherwise; without --enforce an over-budget value is reported but does not fail.

The endpoints are what the benchmark can observe, not the photons or the sound: "ring drawn" is
the frame whose Canvas draws the ring around the next note (the feedback a player sees first);
"picture ready"
is when the page's Picture (with the highlight) is recorded and handed to Compose, before the
Canvas draws it; "highlight set" is the UI state with the first demo note, before any audio
output is confirmed.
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
    ("feedbackStateMedianMs", "Note → cursor moves, median (ms)", 20),
    ("feedbackStateMaxMs", "Note → cursor moves, max (ms)", None),
    (
        "feedbackDrawnMedianMs",
        "Note → ring around the next note drawn, median (ms)",
        20,
    ),
    ("feedbackDrawnMaxMs", "Note → ring around the next note drawn, max (ms)", None),
    (
        "feedbackScreenMedianMs",
        "Note → next note re-coloured, picture ready, median (ms)",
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


def finite(value):
    return (
        isinstance(value, (int, float))
        and not isinstance(value, bool)
        and math.isfinite(value)
    )


def repeated(key):
    """Times measured in every round; feedback is measured once, after the rounds."""
    return key.endswith("Ms") and not key.startswith(("feedback", "peak"))


def round_problems(s, rounds):
    """Each repeated time of a several-round score must have one finite value per round."""
    runs = s.get("runs")
    if runs is None and rounds == 1:
        return []
    if not isinstance(runs, dict):
        return [f"runs = {runs!r} for {rounds} rounds"]
    found = []
    for key, label, _ in METRICS:
        if key not in s or not repeated(key):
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
        for key in ("openStages", "openWarmStages", "zoomStages"):
            if key in s and not isinstance(s[key], dict):
                found.append(f"{name}: {key} = {s[key]!r} is not a mapping")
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
    "zoomFirstPageMs",
    "feedbackDrawnMedianMs",
]


def score_id(s):
    return str(s.get("id", "?"))


def spread_cell(s, key):
    """Fastest–slowest round, or "invalid" when the rounds are not a list (problems() says why)."""
    runs = s.get("runs")
    if runs is None:
        return "–"
    xs = runs.get(key) if isinstance(runs, dict) else None
    if xs is None and isinstance(runs, dict):
        return "–"
    if not isinstance(xs, list):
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
    """Where an open and a zoom went: ms summed per stage (stages overlap across threads)."""
    lines = []
    for key, title in (
        ("openStages", "Open"),
        ("openWarmStages", "Open again, pages kept"),
        ("zoomStages", "Zoom in and back"),
    ):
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
        lines += [
            "",
            f"Times are the median of {'/'.join(f'{r:.0f}' for r in rounds)} rounds; "
            "memory is the peak of them. The note → highlight rows are of one round of 12 notes.",
        ]
    lines += spread_table(scores)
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
