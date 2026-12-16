"""Tests for perf_summary.py: invalid or incomplete data fails apart from over-budget values."""

import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path

import perf_summary


def complete_score(**over):
    s = {"id": "mary", "size": "smallest", "pages": 2}
    for key, _, budget in perf_summary.METRICS:
        s[key] = 1.0 if budget is None else budget / 2
    s.update(
        feedbackRequested=12,
        feedbackEvents=12,
        feedbackScreenExpected=11,
        feedbackScreenSamples=11,
        feedbackDrawnSamples=11,
    )
    s.update(over)
    return s


def run(report, *flags):
    with tempfile.TemporaryDirectory() as d:
        if report is not None:
            (Path(d) / "perf.json").write_text(
                report if isinstance(report, str) else json.dumps(report)
            )
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            code = perf_summary.main(["perf_summary.py", d, *flags])
        return code, out.getvalue()


class PerfSummaryTest(unittest.TestCase):
    def test_complete_data_in_budget_passes(self):
        self.assertEqual(
            run({"device": "x", "scores": [complete_score()]}, "--enforce")[0], 0
        )

    def test_over_budget_fails_only_when_enforced(self):
        report = {"device": "x", "scores": [complete_score(openFirstPageMs=5000)]}
        self.assertEqual(run(report)[0], 0)
        self.assertEqual(run(report, "--enforce")[0], 1)

    def test_rounds_show_the_median_and_spread(self):
        s = complete_score(
            rounds=5, runs={"openFirstPageMs": [400, 900, 500, 450, 480]}
        )
        code, out = run({"device": "x", "scores": [s]}, "--enforce")
        self.assertEqual(code, 0)
        self.assertIn("median of 5 rounds", out)
        self.assertIn("400–900", out)

    def test_invalid_data_fails_even_without_enforce(self):
        missing = complete_score()
        del missing["feedbackDrawnMedianMs"]
        cases = {
            "no file": None,
            "not json": "{",
            "empty corpus": {"device": "x", "scores": []},
            "budget metric absent": {"device": "x", "scores": [missing]},
            "nan": {
                "device": "x",
                "scores": [complete_score(openFirstPageMs=float("nan"))],
            },
            "infinite": {
                "device": "x",
                "scores": [complete_score(pageTurnMs=float("inf"))],
            },
            "string": {"device": "x", "scores": [complete_score(zoomFirstPageMs="12")]},
            "lost highlight samples": {
                "device": "x",
                "scores": [complete_score(feedbackScreenSamples=0)],
            },
            "lost ring samples": {
                "device": "x",
                "scores": [complete_score(feedbackDrawnSamples=10)],
            },
            "fewer events": {
                "device": "x",
                "scores": [complete_score(feedbackEvents=3)],
            },
            "no rounds": {"device": "x", "scores": [complete_score(rounds=0)]},
            "no counts": {
                "device": "x",
                "scores": [complete_score(feedbackRequested=None)],
            },
        }
        for name, report in cases.items():
            with self.subTest(name):
                for flags in ((), ("--enforce",)):
                    code, out = run(report, *flags)
                    self.assertEqual(code, 2)
                    self.assertIn("Incomplete data", out)


if __name__ == "__main__":
    unittest.main()
