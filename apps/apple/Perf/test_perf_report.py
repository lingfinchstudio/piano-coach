"""Note accounting of perf_report: every arrived note has exactly one outcome, or the score is invalid."""

from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

from perf_report import MIN_CLEAN_NOTES, summarise

ENGINE = {
    "readMs": 1,
    "parseMs": 1,
    "layoutMs": 1,
    "indexMs": 1,
    "renderMs": 1,
    "pages": 1,
}


def complete() -> list[dict]:
    """A score's records with every measurement valid: MIN_CLEAN_NOTES notes timed while the test only waited (one
    coalesced) and one excluded."""
    notes = range(MIN_CLEAN_NOTES)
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
        *({"metric": "noteArrived", "note": n, "t": 0.1} for n in notes),
        {"metric": "noteArrived", "note": MIN_CLEAN_NOTES, "t": 0.1},
        *(
            {
                "metric": "noteFeedback",
                "note": n,
                "ms": 12,
                "t": 0.2,
                "hopMs": 1,
                "gradeMs": 2,
                "updateMs": 3,
                "presentMs": 6,
                **({"coalesced": True} if n == 1 else {}),
            }
            for n in notes
        ),
        {"metric": "noteFeedbackExcluded", "note": MIN_CLEAN_NOTES, "reason": "chord"},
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
            (
                summary["notes"],
                summary["notesClean"],
                summary["notesExcluded"],
                summary["notesCoalesced"],
            ),
            (MIN_CLEAN_NOTES, MIN_CLEAN_NOTES, 1, 1),
        )
        self.assertEqual(summary["noteP95Ms"], 12)
        self.assertEqual(
            summary["noteParts"],
            {"hopMs": 1, "gradeMs": 2, "updateMs": 3, "presentMs": 6},
        )

    def test_a_note_timed_while_the_test_acted_is_counted_but_not_budgeted(self):
        records = complete() + [
            {"metric": "noteArrived", "note": 99, "t": 0.9},
            {"metric": "noteFeedback", "note": 99, "ms": 500, "t": 1.5},
        ]
        summary = self.summary(records)
        self.assertEqual(summary["invalid"], [])
        self.assertEqual(
            (summary["notes"], summary["notesClean"]),
            (MIN_CLEAN_NOTES + 1, MIN_CLEAN_NOTES),
        )
        self.assertEqual((summary["noteMaxMs"], summary["noteAllMaxMs"]), (12, 500))

    def test_too_few_clean_notes_is_invalid(self):
        records = [r for r in complete() if r.get("note") != 0]
        summary = self.summary(records)
        self.assertTrue(self.invalid(records))
        self.assertIsNone(summary["noteP95Ms"])

    def test_a_note_without_times_is_not_clean(self):
        records = [
            {k: v for k, v in r.items() if not (k == "t" and r.get("note") == 0)}
            for r in complete()
        ]
        self.assertEqual(self.summary(records)["notesClean"], MIN_CLEAN_NOTES - 1)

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
        records = complete() + [{"metric": "noteArrived", "note": 3}]
        self.assertTrue(self.invalid(records))

    def test_an_outcome_for_another_note_is_invalid(self):
        records = complete() + [{"metric": "noteFeedback", "note": 9, "ms": 5}]
        self.assertTrue(self.invalid(records))

    def test_a_repeated_or_missing_arrival_id_is_invalid(self):
        self.assertTrue(
            self.invalid(complete() + [{"metric": "noteArrived", "note": 0}])
        )
        self.assertTrue(self.invalid(complete() + [{"metric": "noteArrived"}]))


if __name__ == "__main__":
    unittest.main()
