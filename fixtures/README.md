# Shared fixtures

The cross-platform contract for [`spec/matching-rules.md`](../spec/matching-rules.md).
Every platform's unit tests read these files directly.

| Path | Content | Produced by |
| --- | --- | --- |
| `scores/*.musicxml` | Built-in example scores (public-domain melodies, simple arrangements) | `tools/gen_scores.py` |
| `expected/*.expected-events.json` | Expected events per hand selection (`both`, `right`, `left`), rule R1 | `tools/gen_scores.py`, from the score tokens |
| `verovio/*.timemap.json`, `*.mei`, `*.pitches.json` | Verovio 6.4.1 output for each score (`xmlIdSeed: 1`) | `tools/export_verovio.py` |
| `practice/*.json` | Expected events, played-note input with the expected result per note, and the report (rules R2–R5) | Written by hand |
| `tempo/*.json` | Tempo-mode cases: tempo, count-in, expected events with onsets, timed input with the expected result per note, and the report with timing grades (rule R6) | `tools/gen_tempo.py`, from hand-written cases checked against a reference grader |
| `complex/scores/*.musicxml` | Complex scores for rule R8: three hand-written CC0 test scores (`synthetic-*`) and public-domain pieces; sources and licences in `complex/SOURCES.md` | Written by hand / downloaded |
| `complex/expected/*.expected-events.json` | Performance-order expected events (`occurrence`, `graces`, `ornaments`, `arpeggio`), `measures` and `tempoMap` per hand selection (R8.1–R8.7) | `tools/gen_complex.py`, from the MusicXML, independently of Verovio |
| `complex/ties/*.musicxml`, `*.expected-events.json` | A hand-written CC0 score whose tie ends share a notehead with another voice, and the expected events per hand selection (R8.4 shared tie ends); kept apart from `complex/scores/` | Written by hand; expected from `tools/gen_complex.py` |
| `complex/rejected/*.musicxml`, `rejected.json` | Hand-written CC0 scores whose structure R8.3 step 4 rejects; `rejected.json` maps each to the reference reason (wording not compared) | Written by hand; `rejected.json` from `tools/gen_complex.py` |
| `complex/practice/*.json` | Wait-mode cases on a complex score (`score`, `hands`, optional `section` with `fromOccurrence`), R8.8 and R8.10 | `tools/gen_complex.py`, hand-written cases checked against a reference grader |
| `bad/*` | Score files that must fail cleanly (ST-5): empty, truncated MXL, unparseable XML; the 100 001-measure score is generated (see `bad/README.md`) | Written by hand from `scores/twinkle.musicxml` |
| `stars/stars.json` | Star cases for rule R9: report counts, passes or finished, and the expected 0–3 stars, including the 60/80/95 % edges | Written by hand, checked against a reference implementation of R9 |
| `report/practise-measures.json` | "Practise these measures" cases ([report-completion.md](../docs/report-completion.md) 3.2): a score (or inline `events`), hands, optional section, `measureErrors` and kept wrong-note positions, and the expected section with its whole-score first and last event, or `null` | `tools/gen_report.py`, from hand-written cases checked against a reference implementation |
| `complex/tempo/*.json` | Tempo-mode cases with `tempoMap`, arpeggios, graces and ornaments, R8.9 | `tools/gen_complex.py`, hand-written cases checked against a reference grader |
| `omr/twinkle.png`, `omr/twinkle-canon.pdf` | Sheet-music images for the OMR import tests: Twinkle on one A4 page at 300 dpi, and a two-page PDF (Twinkle, Canon in D) that Audiveris reads as two movements. Rendered from this project's own arrangements in `scores/` | `../tools/omr/render_fixtures.py` (Verovio) |
| `library/catalog.json`, `catalog.schema.json` | The song library (D12): 6 levels, the tag vocabulary and every piece with both titles, pinyin, level, tags, key, metre, tempo, measures, duration, source, file and licence | Written by hand; validated by `tools/validate_library.py` |
| `library/scores/*.musicxml` | Library pieces: CC0 engravings of public-domain melodies and PDMX CC0/PDM files; sources and licences in `library/SOURCES.md` | `tools/gen_library.py` / downloaded |
| `hotspots/hotspots.json` | Mistake hotspots and **Practise these measures** (rule R10): saved per-measure counts, the ranked hotspots and the section with its first and last event, including ties, the 8-measure limit, first and last measures, a clean session, History sums, repeats and a pickup | `tools/gen_hotspots.py`, hand-written cases checked against a reference implementation |
| `ladder/ladder.json` | Tempo ladder (rule R11): per finished pass the step, tempo percent, whether it was clean and the move after it, and the saved ladder record, including rounding, the lowest and highest target, dropping back, the first step, missed events and the pass limit | `tools/gen_ladder.py`, hand-written cases checked against a reference implementation |
| `chunks/chunks.json` | Practise in chunks (rule R12): played measures, chunks, steps and per finished pass the step and the move after it, with the saved record, including an odd section, a short section, resets, goal 1, repeats and jumps, a measure repeated in a row and the pass limit | `tools/gen_chunks.py`, hand-written cases checked against a reference implementation |
| `hands/hands.json` | Hands in turn (rule R13): the right-hand, left-hand and both-hands stages and per finished pass the stage and the move after it, with the saved record, including a section through a D.S., resets, goal 1, a section or score with one hand silent and the pass limit | `tools/gen_hands.py`, hand-written cases checked against a reference implementation |
| `metronome/metronome.json` | Count-in and metronome (rule R14): count-in length, beat length and the click schedule with song times and accents, including tempo changes, 75 % and 50 %, a section mid-piece, a pickup, a section of just the pickup, 3/8 and a hand that starts later | `tools/gen_metronome.py`, hand-written cases checked against a reference implementation |
| `fingering/*.json`, `fingering/scores/*.musicxml` | Suggested fingering ([fingering.md](../docs/fingering.md)) for each built-in score and a hand-written CC0 score with chords, leaps and scales: per note `index`, `pitch`, `hand` and `finger` 1–5 | `tools/gen_fingering.py`, from the MusicXML |
| `fingering/outer/*.json`, `fingering/outer/*.musicxml` | The outer note that shows a key event's number ([fingering.md](../docs/fingering.md)) in a CC0 score where chord notes share the outer letter (C4 and C#4), in both note orders and both hands: per event `hand`, `notes`, `outer` note index and its `pitch` | `tools/gen_fingering.py`, from the MusicXML |

## Score provenance

Every built-in score in `scores/` is an original, simplified arrangement written for this project, note by note, as
data in `tools/gen_scores.py`. None is copied, transcribed or derived from a modern edition, engraving,
recording or MusicXML file.

| Score | Composition | Why it may be bundled |
| --- | --- | --- |
| C Major Scale | Exercise | No protected work |
| Twinkle, Twinkle, Little Star | Traditional melody | Public domain |
| Ode to Joy | L. van Beethoven (d. 1827) | Public domain |
| Minuet in G | C. Petzold (d. 1733) | Public domain |
| Für Elise | L. van Beethoven (d. 1827) | Public domain; project arrangement: note values doubled in 3/4, repeats written out, an opening rest bar for the upbeat |
| Canon in D | J. Pachelbel (d. 1706) | Public domain; project arrangement: the ground bass in half notes under four variations of the upper voice |

The arrangements in `scores/` belong to this repository and ship under its terms; no third-party licence applies
to them.

The apps also bundle three pieces from `complex/scores/` (Für Elise, Chopin's Nocturne Op. 9 No. 2 and
Satie's Gymnopédie No. 1). They are not project arrangements: they come from PDMX / MuseScore.com under
CC0 1.0 or the Public Domain Mark 1.0, and each is shown with its attribution line. Their sources and
licences are in [`complex/SOURCES.md`](complex/SOURCES.md). The synthetic and rejected complex scores stay
test-only.
Pieces still under copyright (for example Castle in the Sky or Mariage d'Amour) are never bundled; users
import their own MusicXML instead, and imported files stay on the device.

The song library in `library/` references these pieces too and adds more; its sources and licences are in
[`library/SOURCES.md`](library/SOURCES.md).

Regenerate the library engravings, then validate the catalog (schema, licences and each file's measures, tempo,
metre, key and duration, plus a Verovio render) after changing `library/`:

```powershell
python fixtures/tools/gen_library.py
pip install jsonschema verovio==6.4.1
python fixtures/tools/validate_library.py
```

Regenerate after changing a score:

```powershell
python fixtures/tools/gen_scores.py
pip install verovio==6.4.1
python fixtures/tools/export_verovio.py
```

Regenerate the tempo fixtures after changing a case in `gen_tempo.py`:

```powershell
python fixtures/tools/gen_tempo.py
```

Regenerate the "Practise these measures" fixture after changing a case in `gen_report.py`:

```powershell
python fixtures/tools/gen_report.py
```

Regenerate the complex-score fixtures after changing a score in `complex/scores/` or a case in `gen_complex.py`:

```powershell
python fixtures/tools/gen_complex.py
```

Regenerate the hotspot, ladder, chunk, hands and metronome fixtures after changing a case in `gen_hotspots.py`, `gen_ladder.py`, `gen_chunks.py`, `gen_hands.py` or `gen_metronome.py`, or a score they use:

```powershell
python fixtures/tools/gen_hotspots.py
python fixtures/tools/gen_ladder.py
python fixtures/tools/gen_chunks.py
python fixtures/tools/gen_hands.py
python fixtures/tools/gen_metronome.py
```
