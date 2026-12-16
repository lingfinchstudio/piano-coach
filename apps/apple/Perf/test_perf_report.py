"""Note accounting of perf_report: every arrived note has exactly one outcome, or the score is invalid."""

from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

from perf_report import NOTES, summarise

ENGINE = {
    "readMs": 1,
    "parseMs": 1,
    "layoutMs": 1,
    "indexMs": 1,
    "renderMs": 1,
    "pages": 1,
}


def complete() -> list[dict]:
    """A score's records with every measurement valid: the benchmark's notes, timed but the last, excluded."""
    timed = [
        {"metric": "noteFeedback", "note": n, "ms": 12 + n} for n in range(NOTES - 1)
    ]
    timed[1]["coalesced"] = True
    return [
        {"metric": "coldStart", "ms": 900},
        {"metric": "open", "ms": 300},
        {"metric": "zoom", "ms": 50},
        {"metric": "zoom", "ms": 60},
        {"metric": "engine", "kind": "load", **ENGINE},
        {"metric": "engine", "kind": "relayout", "layoutMs": 10, "renderMs": 10},
        {"metric": "engine", "kind": "relayout", "layoutMs": 10, "renderMs": 10},
        {"metric": "phase", "phase": "scroll", "maxStallMs": 20, "peakMB": 150},
        {"metric": "demoStart", "ms": 2},
        *({"metric": "noteArrived", "note": n} for n in range(NOTES)),
        *timed,
        {"metric": "noteFeedbackExcluded", "note": NOTES - 1, "reason": "chord"},
    ]


class NoteAccounting(unittest.TestCase):
    def summary(self, records: list[dict]) -> dict:
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "iPhone-c-major-scale.jsonl"
            path.write_text("\n".join(json.dumps(r) for r in records), encoding="utf-8")
            path.with_suffix(".quiet").write_text(
                json.dumps({"from": 0, "to": 1}), encoding="utf-8"
            )
            return summarise(path)

    def invalid(self, records: list[dict]) -> list[str]:
        return [m for m in self.summary(records)["invalid"] if "note" in m]

    def test_a_complete_score_is_valid(self):
        summary = self.summary(complete())
        self.assertEqual(summary["invalid"], [])
        self.assertEqual(
            (summary["notes"], summary["notesExcluded"], summary["notesCoalesced"]),
            (NOTES - 1, 1, 1),
        )

    def test_outcomes_without_arrivals_are_invalid(self):
        records = [r for r in complete() if r["metric"] != "noteArrived"]
        self.assertTrue(self.invalid(records))

    def test_a_note_timed_twice_is_invalid(self):
        records = complete() + [{"metric": "noteFeedback", "note": 0, "ms": 400}]
        self.assertTrue(self.invalid(records))

    def test_a_note_both_timed_and_excluded_is_invalid(self):
        records = complete() + [
            {"metric": "noteFeedbackExcluded", "note": 0, "reason": "chord"}
        ]
        self.assertTrue(self.invalid(records))

    def test_a_note_without_an_outcome_is_invalid(self):
        records = complete() + [{"metric": "noteArrived", "note": NOTES}]
        self.assertTrue(self.invalid(records))

    def test_an_outcome_for_another_note_is_invalid(self):
        records = complete() + [{"metric": "noteFeedback", "note": NOTES + 5, "ms": 5}]
        self.assertTrue(self.invalid(records))

    def test_a_repeated_or_missing_arrival_id_is_invalid(self):
        self.assertTrue(
            self.invalid(complete() + [{"metric": "noteArrived", "note": 0}])
        )
        self.assertTrue(self.invalid(complete() + [{"metric": "noteArrived"}]))

    def test_fewer_notes_than_the_benchmark_plays_is_invalid(self):
        records = [
            r for r in complete() if r.get("note") is None or r["note"] < NOTES - 1
        ]
        self.assertTrue(self.invalid(records))

    def test_a_missing_or_excluded_note_without_a_reason_is_invalid(self):
        for outcome, reason in (
            ("noteFeedbackMissing", None),
            ("noteFeedbackExcluded", " "),
        ):
            with self.subTest(outcome=outcome):
                records = [r for r in complete() if r.get("note") != NOTES - 1]
                last = {"metric": outcome, "note": NOTES - 1}
                if reason is not None:
                    last["reason"] = reason
                records += [{"metric": "noteArrived", "note": NOTES - 1}, last]
                self.assertTrue(
                    any("no reason" in m for m in self.invalid(records)), outcome
                )


if __name__ == "__main__":
    unittest.main()
