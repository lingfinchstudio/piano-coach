"""Note accounting of perf_report: every arrived note has exactly one outcome, or the score is invalid."""

from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

from perf_report import MIN_QUIET_NOTES, summarise

TIMED = MIN_QUIET_NOTES

ENGINE = {
    "readMs": 1,
    "parseMs": 1,
    "layoutMs": 1,
    "indexMs": 1,
    "renderMs": 1,
    "pages": 1,
}


def complete() -> list[dict]:
    """A score's records with every measurement valid: TIMED notes timed in the quiet span, one excluded."""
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
        *[
            {"metric": "noteArrived", "note": n, "t": 0.1 + n / 100}
            for n in range(TIMED + 1)
        ],
        *[
            {"metric": "noteFeedback", "note": n, "ms": 12, "t": 0.11 + n / 100}
            for n in range(TIMED - 1)
        ],
        {
            "metric": "noteFeedback",
            "note": TIMED - 1,
            "ms": 14,
            "coalesced": True,
            "t": 0.5,
        },
        {"metric": "noteFeedbackExcluded", "note": TIMED, "reason": "chord", "t": 0.5},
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
            (TIMED, 1, 1),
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

    def test_notes_timed_while_the_test_acted_are_counted_apart(self):
        late = [
            {"metric": "noteArrived", "note": 99, "t": 1.5},
            {"metric": "noteFeedback", "note": 99, "ms": 900, "t": 2.4},
        ]
        summary = self.summary(complete() + late)
        self.assertEqual(self.invalid(complete() + late), [])
        self.assertEqual((summary["notes"], summary["notesDisturbed"]), (TIMED, 1))
        self.assertEqual(summary["noteMaxMs"], 14)

    def test_a_note_shown_after_the_quiet_span_is_disturbed(self):
        records = complete() + [
            {"metric": "noteArrived", "note": 99, "t": 0.9},
            {"metric": "noteFeedback", "note": 99, "ms": 300, "t": 1.2},
        ]
        self.assertEqual(self.summary(records)["notesDisturbed"], 1)

    def test_too_few_undisturbed_notes_are_invalid(self):
        records = [
            {**r, "t": r["t"] + 5}
            if r["metric"] == "noteFeedback" and r["note"] == 0
            else r
            for r in complete()
        ]
        self.assertTrue(self.invalid(records))


if __name__ == "__main__":
    unittest.main()
