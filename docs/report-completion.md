# Report completion (A24, Apple): design

Design baseline for Backlog item A24's report refinement: the practice report offers **Again**, **Back** and
**Practise these measures**. The report actions and Apple flow below are the design. The range rule is decided in
[matching rules R10](../spec/matching-rules.md) (fixture `fixtures/hotspots/hotspots.json`), which replaces
sections 3.2, 6.1 and the proposed deltas PD-A24-1 and PD-A24-2: the hotspots are ranked by count with ties to the
lower measure number, the section spans them with one measure of context on each side, and a span longer than
8 measures falls back to the worst measure with its context. Where this document differs from R10, R10 applies.

Rules cited: [domain.md](domain.md) D1–D12, [matching rules](../spec/matching-rules.md) R1–R9,
[ux.md](ux.md) Navigation ("Report") and Principle. Baseline: `main` at `c64d44f`.

## 1. Scope

In scope (Apple app, wait and tempo mode):

- One action set on both report screens (`ReportView`, `TempoReportView`): **Again**, **Back**, and
  **Practise these measures** when there is a range to offer.
- The report's "Most mistakes" list (up to three written measures) that the third action practises.
- A pure rule in the Practice module that turns a report into one continuous performance-order section (R4.1, R8.10).

Out of scope: P8 mistake hotspots in History and the score, missed/late timing as "mistakes", any new section
editor, Windows (W24) and Android (AN25) UI. They can adopt the shared rule later through its fixture.

## 2. Today (baseline facts)

- The report is a sheet over the practice screen with **Close** (dismisses the sheet, stays on the practice
  screen) and **Practise again** (`practiseAgain`: restart, or a new session when settings changed).
- "Errors by measure" lists every written measure with `measureErrors` (R5, R6.8), sorted by count.
- The practice screen is always pushed on top of the piece detail: `AppNavigation.open` gives `[detail]`,
  Start/Listen append `practice`, and Home's Continue sets `[detail, practice]`.
- `Section(from, to, fromOccurrence)` and `Section.select` implement R8.10: start at `from`'s chosen occurrence,
  end at the last event of the *first* run of consecutive `to` events at or after it. Settings (hands, section,
  mode, tempo, goal) are kept per profile and piece in memory (`PracticeSettingsStore`).
- Wrong-note records (R3, R6.5) carry `event`, the index in the practised section; at most 1000 are kept, while
  `measureErrors` counts every wrong note.

## 3. Range semantics: "Practise these measures"

### 3.1 Terms

- **Section events:** the expected events of the practised section, in performance order (R4.1, R8.10), indexed
  from 0 like the records' `event`.
- **Played measure:** one `(measure, occurrence)` pair (R8.4). Its **run** is the maximal block of consecutive
  section events with that pair. Without repeats or jumps every occurrence is 1 and a run is a written measure.
- **Kept positions of a measure:** the `event` values of the kept wrong-note records with that written measure.

### 3.2 Rule (proposed R10, see PD-A24-1)

Input: the section events, the whole score's events for the same hands, the practised section, the report's
`measureErrors` and its kept wrong-note records. Output: a `Section` *S*, or none.

1. **Rank** the written measures in `measureErrors` by `errors`, most first; ties by the smallest kept position
   (a measure with no kept record sorts after those with one), then by lower measure number.
2. **Focus measures** *F*: the first three ranked measures. The report's "Most mistakes" list shows exactly *F*,
   in rank order, with their counts.
3. **Positions** *P*: the kept positions of every measure in *F*. If *P* is empty, there is no *S*.
4. **Mistake range** *T*: from the first event of the run containing min(*P*) to the last event of the run
   containing max(*P*). *T* is continuous in performance order, so it may pass through a repeat sign, a volta, a
   D.C./D.S. jump or a coda and contain measures with no mistakes.
5. **Candidate** *S*: `from` = the written measure of *T*'s first event, `fromOccurrence` = its occurrence,
   `to` = the written measure of *T*'s last event. Its **selection** is `Section.select` (R8.10) applied to the
   whole score's events for the same hands. Section indices map to whole-score indices by adding the index of the
   practised section's first event. A candidate **qualifies** when its selection
   - begins at the candidate's first event,
   - reaches the candidate's last event (it may go further: R8.10 joins the following events of `to`), and
   - has at most **8** played measures. The cap counts the selection, not *T*: the two differ when R8.10 joins
     later runs of `to` (cases TC-C1–TC-C3).

   A candidate that fails one of the first two conditions is **not expressible** in R8.10.
6. **Fallback.** If *S* does not qualify, use the **hotspot run** instead.
   - The **hotspot measure** *W* is the highest-ranked measure in *F* that has a kept position. That is the
     top-ranked measure unless all its wrong notes are beyond the record cap (R5, TC-M1); *P* is not empty, so *W* exists.
     The ranking stays by `measureErrors`, so *W* is the top-ranked measure even when another focus measure has
     more kept positions (TC-M2).
   - The hotspot run is *W*'s run with the most kept positions, earliest on a tie.
   - The candidate is *S* = `Section(from: m, to: m, fromOccurrence: k)` for that run's `(m, k)`, under the same
     test. If it does not qualify either, there is no *S* (TC-C2).
7. **Offer** *S* only if its selection differs from the practised section's events (otherwise **Again** does the
   same thing).

Consequences, all within R8.10 as written:

- R8.10 ends a section at the first run of `to` at or after the start. A range that passes `to`'s written measure
  once and ends at a later occurrence of it (for example measure 2 time 1 to measure 3 time 2 inside a repeat) has
  no R8.10 form. Step 6 then practises the worst played measure rather than guessing.
- R8.10 joins consecutive events of the same written measure, so a one-measure repeat practised from its 2nd time
  also plays its later times (case TC-R6 below). The selection never adds any other measure, and the 8-measure cap
  counts these joined times.
- The rule never changes grading, stars or the saved report (D1, D11, R9). It reads written measures and
  occurrences only (D3, D9).

### 3.3 Domain and rule check

| Rule | Check |
| --- | --- |
| D1 single judge | The range comes from Practice data (records, `measureErrors`, events); the UI only shows it. |
| D2, D3, R3, R6.5 | Uses the existing record fields (`event`, `measure`); grading unchanged. |
| D4, R4.1–R4.3 | *S* is a continuous section in performance order; the new session's passes, streak and goal follow R4. |
| R4.4 | No action saves the report again; it was saved when the report appeared. |
| R5 | `measureErrors` (all wrong notes) ranks; records (the first 1000) locate. Restart keeps section and goal. |
| D6 | Shared fixture proposed (PD-A24-2) so Windows and Android can match the Apple result. |
| D7, R6 | Tempo reports use the same inputs; missed and late events are not mistakes here. |
| D8, R7.2 | **Back** leaves the practice screen, which stops any demo and releases its notes. |
| D9, R8.3–R8.5, R8.10 | Occurrences and runs come from the expanded order; R8.10 is applied unchanged. |
| D10, R8.11 | Starting the new section jumps to its start. |
| D11, R9 | Stars and best are unchanged; profiles stay separate (settings are per profile and piece). |
| D2, D5, D12, R1, R2, R8.1–R8.2, R8.6–R8.9 | Not affected. |

## 4. Apple UI flow

```mermaid
stateDiagram-v2
    Detail --> Practice: Start / Continue
    Practice --> Report: goal, pass limit, tempo finish, End
    Report --> Practice: Again (same settings)
    Report --> Practice: Practise these measures (section S)
    Report --> Detail: Back
```

Report layout (both modes): the existing summary, then **Most mistakes** (the focus measures, "Measure 7 · 3"),
then the existing details. The actions:

| Control | Place | Label and identifier |
| --- | --- | --- |
| Back | toolbar, cancellation (Esc) | "Back", `reportBack` |
| Again | toolbar, confirmation (Return) | "Again", `reportAgain` |
| Practise these measures | under Most mistakes, only when *S* exists | "Practise these measures" with the range ("m. 5–7", R8.10 title form `measuresTitle`), `reportPractiseMeasures` |

The sheet cannot be swiped away (`interactiveDismissDisabled`), and **Close** goes: every way out is one of the
three actions, so the state after the report is always defined. Each action dismisses the sheet first, so a
second tap does nothing.

State after each action:

| Action | Screen | Settings (per profile and piece) | Session | History |
| --- | --- | --- | --- | --- |
| Again | Practice screen | The **current** settings, the ones the chip shows when Again is tapped. They are the reported session's settings unless the user changed them during the run; such changes apply as ux.md [Practice settings → When changes apply](ux.md#practice-settings) says (in a plain wait session, the next pass), and Again starts that pass. | New session with the current settings, cursor at its first event, pass 1, streak 0, clock not started (wait) or count-in (tempo); following on | Unchanged |
| Practise these measures | Practice screen | `section` = *S* and `hands` = the reported session's hands (*S* was computed from their events); mode, tempo, metronome and goal are the current ones; the chip shows the new range | New session on *S*, starting at its first event; following jumps there (D10) | Unchanged |
| Back | Piece detail (also after Home → Continue, which puts the detail one step back) | Unchanged; after Practise these measures the card shows *S* | Practice screen closed: session stopped, demo stopped, notes released | Unchanged; the detail's best stars include this practice |

No action is offered for the missing range: with no *S* the report shows **Again** and **Back** only.

Settings changed during the run (one oracle for AC2): the report describes the session that ran, section *A*. If
the user changed the section to *B* in the chip during that run, **Again** practises *B*, and the chip already
shows *B*. This is today's `practiseAgain` behaviour, kept. **Practise these measures** is computed from *A*'s
events and replaces *B* with *S*.

## 5. Acceptance criteria

- **AC1.** Both report screens show **Back** and **Again**; neither shows **Close**; swipe-down does not dismiss.
- **AC2.** **Again** opens the practice screen with a new session (pass 1, streak 0) using the current settings,
  the ones the chip shows when Again is tapped, and saves no extra history entry. With no change during the run
  that is the reported section *A*; after the section was changed to *B* during the run it is *B* (section 4).
- **AC3.** **Back** shows the piece detail, whether the practice was opened from the detail or from Home's Continue;
  the practice session and any demo are stopped.
- **AC4.** "Most mistakes" lists the focus measures of rule 3.2 step 2, in rank order.
- **AC5.** **Practise these measures** is shown exactly when rule 3.2 gives an *S*, labelled with *S*'s range;
  tapping it starts a new session whose events are `S.select` of the score for the reported hands and sets the
  stored section to *S* and the stored hands to the reported ones.
- **AC6.** For every case in the shared fixture (PD-A24-2), the Apple rule returns the expected section and first
  and last event, or none.
- **AC7.** Existing accessibility identifiers are kept; the UI tests that tapped **Close** are updated in the
  same change (ux.md "Platforms").

## 6. Test cases

### 6.1 Shared fixture cases (proposed `fixtures/report/practise-measures.json`)

Each case: `score` (or inline `events`), `hands`, optional `section`, `measureErrors`, `wrongNoteEvents` (the kept
records' `event`, in order, so indices in the practised section) and `expected` (`from`, `fromOccurrence`, `to`,
`firstEvent`, `lastEvent` as whole-score event indices) or `null`. Hands are right unless the case says otherwise;
`m.k` is measure *m*, occurrence *k*. Event orders:

- `synthetic-ds-coda` right: 0–1 1.1, 2–3 2.1, 4–5 1.2, 6 3.1, 7 4.1, 8 5.1, 9–10 1.3, 11 3.2, 12 4.2, 13 6.1.
  Both hands: 0–1 1.1, 2–3 2.1, 4–5 1.2, 6–7 3.1, 8–9 4.1, 10 5.1, 11–12 1.3, 13–14 3.2, 15–16 4.2, 17 6.1.
- `synthetic-single-staff` right: 0 0.1, 1–3 1.1, 4 2.1, 5–7 3.1, 8–10 3.2, 11–13 3.3, 14 4.1, 15 0.2, 16–18 1.2,
  19 2.2.
- `synthetic-nested-repeats` right: 0–1 1.1, 2 2.1, 3 3.1, 4 2.2, 5 3.2, 6 4.1, 7–8 1.2, 9 2.3, 10 3.3, 11 2.4,
  12 3.4, 13 5.1 …. Left (no measure 1): 0 2.1, 1 3.1, 2 2.2, 3 3.2, 4 4.1, 5 2.3 ….
- `twinkle` (plain) right: measure *m* starts at event 0, 4, 7, 11, 14, 18, 21, 25, 28, 32, 35, 39 for
  *m* = 1…12 (42 events). Left: 0 1.1, 1–2 2.1, 3–4 3.1, 5–6 4.1, ….
- Inline `repeat-10` (one event per played measure, no score file): 0 1.1, 1–10 2.1–2.10, 11 3.1. It is the
  shortest order where R8.10's joining takes a selection past the cap.

| ID | Kind | Score, hands, section | Records (`event`) and `measureErrors` | Expected |
| --- | --- | --- | --- | --- |
| TC-P1 | normal | twinkle | 7, 15; {3:1, 5:1} | 3/1–5, events 7–17 |
| TC-P2 | boundary: selection of 8 played | twinkle | 0, 25; {1:1, 8:1} | 1/1–8, events 0–27 |
| TC-P3 | boundary: selection of 9 played → hotspot | twinkle | 0, 28; {1:1, 9:1} | 1/1–1, events 0–3 |
| TC-P4 | normal: inside a section | twinkle, 5–8 | 4 (section index); {6:1} | 6/1–6, events 18–20 |
| TC-P5 | normal: top three, tie by position | twinkle | 21, 22, 32, 33, 33, 35, 36, 39, 40; {7:2, 10:3, 11:2, 12:2} | 7/1–11, events 21–38 (measure 12 not focused) |
| TC-R1 | volta crossing | ds-coda | 3, 6; {2:1, 3:1} | 2/1–3, events 2–6 (through the repeat back to 1.2) |
| TC-R2 | D.S. jump crossing | ds-coda | 8, 8, 9; {1:1, 5:2} | 5/1–1, events 8–10 |
| TC-R3 | not expressible → hotspot | ds-coda | 6, 11, 12; {3:2, 4:1} | 3/1–3, events 6–6 |
| TC-R4 | selection of 10 played → hotspot | ds-coda | 0, 13; {1:1, 6:1} | 1/1–1, events 0–1 |
| TC-R5 | tie by first position, not number | ds-coda | 7, 8, 9, 11; {1:1, 3:1, 4:1, 5:1} | 4/1–1, events 7–10 (measure 3 not focused) |
| TC-R6 | one-measure repeat run | single-staff | 9; {3:1} | 3/2–3, events 8–13 (R8.10 joins 3.2 and 3.3) |
| TC-R7 | D.C. crossing | single-staff | 14, 16; {1:1, 4:1} | 4/1–1, events 14–18 |
| TC-R8 | nested repeat, not expressible | nested-repeats | 2, 5; {2:1, 3:1} | 2/1–2, events 2–2 |
| TC-R9 | section from a 2nd time | ds-coda, 1 time 2–4 | 1 (section index); {1:1} | 1/2–1, events 4–5 |
| TC-C1 | cap boundary: joined selection of exactly 8 is kept | repeat-10 | 3; {2:1} | 2/3–2, events 3–10 (*T* is 1 played measure; the selection joins 2.3–2.10) |
| TC-C2 | cap boundary: joined selection of 9 → hotspot, which also selects 9 | repeat-10 | 2; {2:1} | `null` |
| TC-C3 | *T* within the cap, selection over it → hotspot | repeat-10 | 0, 0, 1; {1:2, 2:1} | 1/1–1, events 0–0 (*T* = 1.1–2.1 is 2 played; its selection 1.1–2.10 is 11) |
| TC-M1 | fallback with mixed records: top measure has only truncated records | twinkle | 0, 39; {6:5, 1:1, 12:1} | 1/1–1, events 0–3 (*W* = measure 1: measure 6 ranks first but has no kept record) |
| TC-M2 | fallback to the top-ranked hotspot when only the aggregate makes it top | twinkle | 0, 39, 40, 41; {1:5, 12:3} | 1/1–1, events 0–3 (measure 1 ranks first on its count with one kept record; measure 12 has three) |
| TC-M3 | hotspot picks the run with the most kept positions | ds-coda | 0, 4, 9, 9, 13; {1:4, 6:1} | 1/3–1, events 9–10 (the 3rd time of measure 1) |
| TC-H1 | hands: left, plain | twinkle, left | 1, 5; {2:1, 4:1} | 2/1–4, events 1–6 |
| TC-H2 | hands: both, volta crossing | ds-coda, both | 3, 6; {2:1, 3:1} | 2/1–3, events 2–7 |
| TC-H3 | hands: left, not expressible → hotspot | nested-repeats, left | 0, 3; {2:1, 3:1} | 2/1–2, events 0–0 |
| TC-H4 | hands: both, cap → hotspot | twinkle, both | 0, 28; {1:1, 9:1} | 1/1–1, events 0–3 |
| TC-F1 | failure: no mistakes | twinkle | none; {} | `null` |
| TC-F2 | failure: same as practised section | twinkle, 6–6 | 0; {6:1} | `null` |
| TC-F3 | failure: no kept record | twinkle | none; {5:2} (records beyond the cap) | `null` |

Each `from/fromOccurrence–to` above is `Section(from:to:fromOccurrence:)`. A reference implementation in
`fixtures/tools/` checks the file, as for `stars.json`.

### 6.2 Apple unit tests (CoreTests, run by `swift test`)

- U1: every fixture case above (AC6).
- U2: ranking and focus list (AC4), including a measure with only uncapped errors (sorts last).
- U3: the report's action model: which actions show, the range label (`measuresTitle`, e.g. "m. 3 (time 2)"),
  for a wait report and a tempo report with the same records (AC1, AC5 data part).
- U4: applying *S* to `PracticeSettings` sets the section and the reported hands, keeps mode, tempo, metronome and
  goal, and `validated` keeps *S*; with hands changed during the run, the reported hands win (AC5).

### 6.3 Simulator UI tests (XCUITest, fake piano)

- E1 (AC2): Twinkle, right hand, goal 1, a scripted pass with one wrong note, End → report → **Again** → practice
  screen, progress "Pass 1", chip unchanged; History has one entry, not two.
- E1b (AC2, changed during the run): Twinkle, section m. 1–4, goal 1; during the pass the chip's section is changed
  to m. 5–8; the pass ends with the goal reached → the report describes m. 1–4 → **Again** → the chip shows
  "m. 5–8", progress "Pass 1" and the cursor is at measure 5; History has one entry, for m. 1–4.
- E2 (AC3): from the detail and from Home's Continue, report → **Back** → the detail is shown; History has the
  entry and the best stars.
- E3 (AC4, AC5): a wrong note before an event in measure 3 → "Most mistakes" shows Measure 3 →
  **Practise these measures** ("m. 3") → chip shows "m. 3"; **Back** from the next report → the card shows m. 3.
- E4 (AC5 failure): a clean pass → no `reportPractiseMeasures`.
- E5 (AC1): swipe down on the report → it stays; no `Close` button.
- E6 (tempo): the E3 journey in tempo mode with a timed script.
- Updated: `PieceDetailUITests`, `ProfilesUITests` and `FakePianoUITests` that tapped **Close** then
  `practiceBack` use `reportBack` (AC7).

## 7. Evidence plan

| Evidence | Proves | Does not prove |
| --- | --- | --- |
| `swift test` locally (Windows, see the Apple README) and the PR job "Core tests (Linux)" | Rule 3.2 on every fixture case; ranking; action model; settings change (U1–U4) | Anything drawn or tapped |
| PR job "Format and lint" (also ruff on `fixtures/tools`) | Formatting of Swift and the reference tool | Behaviour |
| Simulator E2E job "E2E on iOS Simulator (fake piano)" with screenshots | E1, E1b and E2–E6 on iPhone simulator, the report on iPad landscape | Physical devices |

Apple PR CI runs only lint and Linux core tests: no app build, IPA, Mac app or UI tests (they are skipped for
`pull_request`). The simulator E2E runs on a push to an `apple-*` branch or `gh workflow run Apple --ref <branch>`;
its run ID and screenshot artifact are recorded on A24 at the exact revision. Not proved by any of these, and
kept as A7/device gaps: the real FP-10 over USB or Bluetooth, audible demo or metronome after **Again**, touch on
a physical iPhone/iPad, Mac Catalyst (Esc/Return), VoiceOver reading of the actions, and Windows/Android parity.

## 8. Proposed deltas (not applied)

| ID | Target | Change | Why |
| --- | --- | --- | --- |
| PD-A24-1 | `spec/matching-rules.md` new **R10** "Practise these measures"; domain.md glossary entry "Mistake range" and a line in Contexts (Practice owns it) | Rule 3.2 as written here | A shared, testable rule so every platform offers the same range (D6). Existing rules are unchanged. |
| PD-A24-2 | `fixtures/report/practise-measures.json` and a reference tool in `fixtures/tools/`; `fixtures/README.md` row | The cases in 6.1, including the inline `events` form used by `repeat-10` | D6 order: fixtures after the rule. |
| PD-A24-3 | `docs/ux.md` Navigation "Report" row | "Most mistakes" (up to 3), the three actions, no Close or swipe-away, and the states in section 4 | UX wording follows the design. |
| PD-A24-4 (deferred, not needed for A24) | R8.10 | Optional `toOccurrence` so a section can end at a later time through `to` | Would remove fallback cases TC-R3 and TC-R8. It changes the Section contract on every platform, so it is not proposed for this item. |

Decisions taken here as Product/Design and open to the reviewer: three focus measures, the 8-played-measure cap,
the hotspot fallback (the highest-ranked focus measure with a kept record, under the same cap), wrong notes only
(not missed/late), removing **Close**, **Again** using the current chip settings, and **Practise these measures**
restoring the reported hands.
