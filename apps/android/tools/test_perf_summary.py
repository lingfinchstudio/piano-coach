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
        feedbackRequested=60,
        feedbackEvents=60,
        feedbackScreenExpected=55,
        feedbackScreenSamples=55,
        feedbackDrawnSamples=55,
    )
    s.update(over)
    return s


def rounds_of(score, n):
    runs = {k: [score[k]] * n for k in score if perf_summary.repeated(k)}
    return {**score, "rounds": n, "runs": runs}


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
        s = rounds_of(complete_score(), 5)
        s["runs"]["openFirstPageMs"] = [400, 900, 500, 450, 480]
        code, out = run({"device": "x", "scores": [s]}, "--enforce")
        self.assertEqual(code, 0)
        self.assertIn("median of 5 rounds", out)
        self.assertIn("400–900", out)

    def test_rounds_without_one_finite_time_per_round_are_incomplete(self):
        def short(s):
            s["runs"]["openFirstPageMs"].pop()

        def nan(s):
            s["runs"]["zoomFirstPageMs"][0] = float("nan")

        cases = {
            "fractional rounds": lambda s: s.update(rounds=1.5),
            "no runs": lambda s: s.pop("runs"),
            "a round missing": short,
            "a round not finite": nan,
        }
        for name, spoil in cases.items():
            s = rounds_of(complete_score(), 5)
            spoil(s)
            for flags in ((), ("--enforce",)):
                with self.subTest(name, flags=flags):
                    code, out = run({"scores": [s]}, *flags)
                    self.assertEqual(code, 2, out)

    def test_note_p95_is_budgeted_not_only_the_median(self):
        report = {
            "scores": [complete_score(feedbackDrawnMedianMs=9, feedbackDrawnP95Ms=24.5)]
        }
        self.assertEqual(run(report)[0], 0)
        code, out = run(report, "--enforce")
        self.assertEqual(code, 1, out)
        self.assertIn("ring around the next note drawn, p95 (ms) = 24 > 20", out)

    def test_note_rounds_show_their_spread(self):
        s = rounds_of(complete_score(), 5)
        s["runs"]["feedbackDrawnMaxMs"] = [12, 27.6, 14, 22, 15]
        code, out = run({"scores": [s]}, "--enforce")
        self.assertEqual(code, 0, out)
        row = "| Note → ring around the next note drawn, max (ms) | 12–28 |"
        self.assertIn(row, out)
        self.assertIn("60 per score", out)

    def test_missing_notes_are_incomplete_and_shown_invalid(self):
        def no_spread(s):
            del s["runs"]["feedbackDrawnP95Ms"]

        def null_round(s):
            s["runs"]["feedbackDrawnMaxMs"][2] = None

        def gone(s):
            del s["feedbackDrawnMaxMs"]
            del s["runs"]["feedbackDrawnMaxMs"]

        cases = {
            "fewer than 50 notes": lambda s: s.update(
                feedbackRequested=12, feedbackEvents=12
            ),
            "a round's p95 missing": no_spread,
            "a round without notes": null_round,
            "an unbudgeted spread time missing": gone,
        }
        for name, spoil in cases.items():
            s = rounds_of(complete_score(), 5)
            spoil(s)
            for flags in ((), ("--enforce",)):
                with self.subTest(name, flags=flags):
                    code, out = run({"scores": [s]}, *flags)
                    self.assertEqual(code, 2, out)
                    self.assertIn("Incomplete data", out)
            if name != "fewer than 50 notes":
                spread = run({"scores": [s]})[1].split("Spread")[1]
                self.assertIn("invalid", spread, name)

    def test_malformed_shapes_are_incomplete_not_a_crash(self):
        valid = rounds_of(complete_score(id="valid"), 5)

        def bad(**over):
            return {**rounds_of(complete_score(id="bad"), 5), **over}

        def bad_runs(key, value):
            s = rounds_of(complete_score(id="bad"), 5)
            s["runs"][key] = value
            return s

        cases = {
            "runs is a list": [valid, bad(runs=["not a mapping"])],
            "runs is a number": [valid, bad(runs=42)],
            "a repeated time is a number": [bad_runs("openFirstPageMs", 42)],
            "a repeated time is a mapping": [valid, bad_runs("zoomFirstPageMs", {})],
            "stages are a list": [valid, bad(openStages=[{"x": 1}])],
            "stages are a number": [valid, bad(zoomStages=7)],
            "id is a number": [valid, bad(id=3, rounds=0)],
        }
        for name, scores in cases.items():
            for flags in ((), ("--enforce",)):
                with self.subTest(name, flags=flags):
                    code, out = run({"device": "x", "scores": scores}, *flags)
                    self.assertEqual(code, 2, out)
                    self.assertIn("Incomplete data", out)

    def test_ab_shows_both_ways_with_their_spread(self):
        shipped = rounds_of(complete_score(), 5)
        shipped["runs"]["pageTurnMs"] = [40, 60, 50, 45, 55]
        baseline = rounds_of(complete_score(pageTurnMs=90), 5)
        baseline["runs"]["pageTurnMs"] = [80, 120, 90, 85, 95]
        report = {
            "scores": [shipped],
            "ab": {
                "variable": "pageImage",
                "shipped": "bitmap",
                "baseline": "picture",
                "scores": [baseline],
            },
        }
        code, out = run(report, "--enforce")
        self.assertEqual(code, 0, out)
        self.assertIn("A/B of pageImage", out)
        self.assertIn("| Page turn (ms) | 50 (40–60) / 90 (80–120) |", out)

    def test_malformed_ab_is_shown_not_a_crash(self):
        cases = [
            [1],
            {"scores": 3},
            {"scores": [{"id": "mary", "pageTurnMs": "x"}]},
        ]
        for ab in cases:
            with self.subTest(ab=ab):
                code, out = run({"scores": [complete_score()], "ab": ab})
                self.assertEqual(code, 0, out)
                self.assertIn("invalid", out.split("A/B")[1])

    def test_page_turn_stages_are_tabled_and_checked(self):
        s = complete_score(pageTurnStages={"pageDraw": 12.5})
        code, out = run({"scores": [s]})
        self.assertEqual(code, 0, out)
        self.assertIn("| pageDraw | 12 |", out)
        code, out = run({"scores": [complete_score(pageTurnStages=[1])]})
        self.assertEqual(code, 2, out)

    def test_invalid_data_fails_even_without_enforce(self):
        missing = complete_score()
        del missing["feedbackDrawnP95Ms"]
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
