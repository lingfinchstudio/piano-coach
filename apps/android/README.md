# Android app

Native Android app: Kotlin + Jetpack Compose, `android.media.midi` (USB and Bluetooth LE MIDI),
Oboe for sound and Verovio (C++ via NDK) for engraving. Tablet-first, adapts to phones. Android 10+.

It passes the shared [fixtures](../../fixtures/README.md) for the [matching rules](../../spec/matching-rules.md)
and follows the [domain](../../docs/domain.md).

## Install (sideload)

1. Open the latest green run of the **android** workflow on branch `main` and download
   the `piano-coach-debug-apk` artifact (a zip containing `app-debug.apk`), or run
   `gh run download <run-id> -n piano-coach-debug-apk`.
2. Copy the APK to the tablet/phone and open it (allow "Install unknown apps" for your file
   manager), or run `adb install -r app-debug.apk`.

It is a debug build signed with the debug key; it is not on the Play Store.

## Navigation

The app has four places: **Home** (continue the last piece, today against the daily goal, recent
pieces), **Library**, **History** and **Settings** (piano, profiles, display, About). On phones they
are in a bottom navigation bar; from 600 dp wide (tablets, phones in landscape) in a navigation
rail. The piano status pill at the top shows the connection; tap it to reconnect or disconnect.
The calm Material 3 theme follows the system light/dark setting.

Tapping a piece in the Library or under recent pieces opens its **detail**: titles, composer,
level, best stars, a score preview and the practice settings card (hands, section, wait or tempo
mode, tempo presets 50/75/90/100 %, and **More settings** for a custom tempo, the clean-pass goal
and the metronome). Each profile's settings of each piece (section, hands, tempo %, tempo ladder,
chunks, hands in turn and metronome) are kept across launches and come back when the piece opens;
a piece without any opens with the defaults. Mode and goal are not per piece. **Start** opens practice; **Listen** opens it playing the demo. The ⋯ menu holds
practice history and, for imported pieces, Edit details and Remove. **Continue practising** on Home
skips the detail and goes straight to practice.

The **practice screen** is full screen, the score at least 75 % of it. The top bar has Back, the
title, the settings chip (for example `Right · 75 % · m. 5–12`), a piano status dot and a ⋯ menu
(Report, Practice history, Piano). The chip pauses practice and opens the settings in a bottom
sheet; the piano sheet lists devices (and, in debug builds, the fake piano). The bottom transport
has play/pause (Start in tempo mode), restart, the status line, the demo, the on-screen keyboard
toggle and the zoom menu. On a phone in landscape the two bars share one row. The keyboard shows
while no piano is connected and can be hidden or shown with one tap. If the piano disconnects,
practice pauses with a banner and **Reconnect**; it carries on once the piano is back.

With a hardware keyboard the practice screen takes shortcuts: **Space** play/pause (Start in
tempo mode), **R** restart, **D** demo, **H** hands (both → right → left), **[** / **]** previous /
next section (the same length, stopping at the piece's ends; nothing with the whole piece),
**+** / **−** zoom and **Esc** back. With Android's *Remove animations* on, the score jumps to
the cursor instead of scrolling and the report's stars appear at once.

The **report** fills the screen: stars, a new best or the best so far, the measures with most
mistakes, then the details. **Again** restarts the section, **Practise these measures** sets the
section to the (up to three) measures with most mistakes, **Back** returns to where practice was
opened, and × returns to the score.

## Connect the piano (Roland FP-10)

The app never opens a device by itself; you pick it under **Settings ▸ Piano** (or tap the piano pill).

- **USB:** connect the FP-10's USB-B port to the tablet with a USB-OTG cable; it appears in the
  list as `USB`. Tap **Use**.
- **Bluetooth:** turn on the FP-10's Bluetooth (hold the Function button and press the
  Bluetooth key, see the FP-10 manual), tap **Find Bluetooth MIDI**, allow the
  Nearby-devices permission, then tap **Use** on `FP-10` (`BT`). Do not pair it in system
  Bluetooth settings first: the app asks to pair it itself (confirm the Android pairing prompt),
  because an unpaired FP-10 sends its keys but silently drops the demo's notes. It then checks the
  piano takes MIDI with one acknowledged write (All Notes Off) before playing demos on it.
- If the piano disconnects the app says so, pauses practice and shows the on-screen keyboard; pick
  the piano again (the banner's **Reconnect**) to carry on. Without a piano you can practise with the on-screen keyboard.

## Practise

Pick a score, choose hands and a measure range, then play. The current notes are blue, notes
already played in a chord turn green, a wrong note flashes red on the keyboard. After each pass
the cursor goes back to the section start; reaching the clean-pass goal ends the session and
shows the report (accuracy, mistakes by measure, the wrong notes). **Listen** (on the piece's
page and in practice, one tap) plays the selected hands and section with highlighting at the
chosen tempo while the score cursor follows; tapped while the piece loads, it plays once loaded.
It never counts as a pass.

Scores are practised and played in performance order (R8): repeats, first/second endings,
D.C./D.S. al Fine/Coda are expanded, so a repeated measure is played (and graded) each time
round. A section runs from measure **from** at the chosen **pass** (shown when that measure is
played more than once; 1 = its first time) to the first **to** after it, so a section can cross a
repeat. Grace notes and ornaments are never required; an arpeggiated chord is one event whose
notes may come in any order. A tied note is held, not struck again, and so is another voice's note
hidden under or drawn on its tie end (R8.4); a separate notehead at that pitch is struck. The tempo follows every tempo change in the score (a tempo map), and
the demo plays silent measures and trailing rests to the end of the section.

The expected notes, measures and tempo are read from the MusicXML itself; Verovio only engraves
the score and supplies the note ids that are highlighted (linked by written measure, beat and
pitch; an arpeggio's later notes are linked through their chord). The piano part is the first part
with two staves, else the part named piano, else the first part; a one-staff piano is the right
hand. A score whose structure or tempo cannot be expanded or represented (for example an
unmatched jump or an astronomically large tempo) is refused with a visible error.

Where the demo sounds:

- With a piano connected (one that has a MIDI in), the demo plays **on the piano** over MIDI
  (channel 1) and this device stays silent; the status line says "Demo playing on the piano".
- With no piano connected, it plays on this device (phone or tablet).
- If the piano is disconnected or unplugged mid-demo, its notes are released (all notes off) and
  the demo carries on on this device.
- **Stop listening**, leaving the app (home, another app) and closing it release every note on the
  piano: a note-off for each sounding note, then CC123 (All Notes Off). Closing the connection
  does the same.
- If the piano's MIDI in cannot be opened (busy, or it fails), or a Bluetooth piano fails the
  check at connect (pairing did not succeed, it refused or did not answer the test write; only
  "acknowledged writes not supported" passes), its keys still work and the demo plays on this
  device with a red notice that keeps the cause. If the piano stops taking messages mid-demo,
  that demo stops and says so, and the next demo plays on this device until the piano is
  reconnected; if only the final all notes off at the end of the demo fails, the error is shown
  too. A release that does not get through (on stop,
  at the end, or while disconnecting) leaves a "Notes may still sound on <piano>" warning, one
  line per piano, which stays after the piano is gone. A piano is recognised by its Bluetooth
  address or USB serial number, not its name: reconnecting that same piano sends all notes off
  and clears its line; another device with the same name does not. A piano that reports neither
  cannot be recognised, so its line says to switch it off and on, and **Dismiss** clears the
  warning. The demo is never silent.
- The on-screen keyboard and the metronome always sound on this device.

Following the score: the current measure is tinted blue in wait mode, tempo mode and the demo,
and the view keeps it and the next system on screen, turning a whole system at a time across
page breaks. Changing the section or restarting jumps back to the section start. Scroll the
score by hand to look elsewhere: following pauses until you tap **跟随 Follow**.

## Mistake hotspots

Every saved session keeps its wrong notes per written measure (`measureMistakes`, R10). The report
lists the session's **Most mistakes** ("m. 7 · 3", up to three, most first), and History lists the
same for the piece summed over the active profile's saved sessions. **Practise these measures**
sets the section to the hotspots with one measure of context (the worst measure only when that
would pass eight measures) and the hands to the report's hands, or the piece's current hands from
History, switching to both hands when a hotspot has no notes for them. That section and those hands are kept in
the piece's settings (R10.8). Mode, tempo and the other settings stay; a new session starts at the section start. The report and History cover the whole
screen on Android, so the score is never tinted beside the list.

History counts only measures of the piece (R10.4). A piece's measures are known once it has loaded
in this session; until then History shows the saved counts as they are, and **Practise these
measures** loads the piece first, then starts practice only if its real measures still give a
section. If none do (for example the score was edited and those measures are gone), History says so
and stays open; it never falls back to the whole piece. Section and hands are not yet saved per
piece (backlog AN31).

## Fingering

Finger numbers 1–5 are engraved on the score by Verovio, right hand above the notes and left
hand below, per [docs/fingering.md](../../docs/fingering.md). Each note shows, in order of
precedence: your own mark, the score's `<fingering>`, or a suggestion from the shared rules
(drawn in grey). Fingering is guidance only and never graded.

- **Display fingering** (Settings › Display, or the practice ⋯ menu) is **Off**, **Key notes**
  (default) or **All**. Your marks and the score's own fingering show unless it is Off. With Key
  notes a grey suggestion is drawn only at the hand's first note, the first note after a rest (a
  gap in that hand; unplayed cue notes count as silence) or at
  a slur start, and where the hand position moves (thumb-under, crossover, shift). A chord gets
  one number, on its outer note. All puts a suggestion on every note. The earlier on/off switch
  reads as Off, or Key notes when it was on.
  The switch survives restarts and changing it keeps practice where it is.
- On the practice screen, tap a note head (outside the demo) to open **Finger for …**: pick 1–5,
  **No finger** to hide it, or **Use the score's or suggested finger** to remove your mark.
- Marks are saved per piece in `fingering.json` in the app's files and survive restarts;
  deleting an imported score forgets its marks. A file that cannot be read is renamed to
  `fingering.json.unreadable` (never overwritten) and a banner says so; if it cannot even be
  set aside, new marks are refused rather than saved over it.

## Library

The app bundles the 43 pieces of the song catalog (`fixtures/library/catalog.json`, D12), levels
1–6 from 启蒙 Starter up. The score button (♪ and the current title) opens the library: search by
Chinese or English title, composer or pinyin (whole syllables or initials: `mlh` finds 茉莉花),
pick a level, filter by period, type, origin, skill (OR within a group, AND across groups) and
length, and sort by level, title or recently practised. Each row shows both titles, the level,
key, metre and length; ⓘ shows the piece's tags and its attribution. Imported scores join the
library with the details you give them (below); without a level, and for bundled pieces outside the
catalog, they show as **未分级 Unrated**. Pieces from PDMX show their
credit under the score, and **Licenses → Music credits** lists every attribution.

Also bundled outside the catalog: two longer public-domain pieces for practising page
turns, a simplified Bach Prelude in C (BWV 846, 35 measures, 6 pages on a tablet) and Pachelbel's
Canon in D (21 measures). They are generated by `tools/gen_long_scores.py` into `scores/`; they
are original arrangements released under CC0 (sources and rights: [`scores/SOURCES.md`](scores/SOURCES.md)).
Copyrighted pieces (for example *Castle in the Sky* or *Mariage d'Amour*) are not bundled; import
your own copy instead.

## Tempo mode

**Tempo mode** (next to **Wait mode**) plays the section once against the clock instead of
waiting for each note (R6):

- **speed %** scales the score's tempo map from 50% to 120% (120 BPM if the score has no tempo);
  the status line shows the resulting BPM at the section start, and later tempo changes keep
  their ratio.
- **Start** always counts in one bar (R14): as many clicks as quarters in the section's first played
  measure, rounded up (the next measure's when the first is a pickup), at least 2, the first accented.
  Then every note is due on its beat. **Metronome** (under the detail's More, off by default) also clicks
  each played measure's quarters through the run, accenting the bar start and following tempo changes;
  in wait mode it only counts in one bar before the first pass and after a restart, and a played note
  ends that count-in. There is no separate count-in setting; an old one is ignored. Clicks are soft,
  come from the app's synth (never the MIDI piano) and are never graded.
- A note played within ±100 ms of its beat is **on time**, up to ±250 ms **early** or **late**
  (a chord counts by its last note, an arpeggiated chord by its first); a note not played by 250 ms after its beat is **missed**. A
  wrong note is counted for the nearest beat and flashes red.
- Notes are graded by the time the piano stamped them, not when they reached the app: a note that
  arrives late (slow USB/Bluetooth delivery) is still graded at its own time, even if its beat had
  already been marked missed; an open report updates with it.
- **Pause** freezes the clock (nothing is missed while paused); **Restart**, changing speed,
  hands or section, and **Listen** set the run back to the start.
- When the last note is graded the report opens: on time / early / late / missed, mean offset
  (negative = early) and mean absolute offset, accuracy, and each note's grade.

A finished tempo run is saved in the practice history with its stars, speed and on-time/early/late/missed counts; a late regrade while its report is open updates the saved entry.

### Tempo ladder

**Tempo ladder** (under More, tempo mode only, off by default) builds the section up to the chosen
speed in five steps at 60, 70, 80, 90 and 100 % of it (R11); a step may be slower than 50 %. Each
finished run (a pass) starts the next at once with its own count-in. A pass is clean with no wrong
note and nothing missed. Two clean passes in a row go up a step (on the last step they complete the
ladder), two unclean ones go down a step (never below the first); a session also ends after 100
passes. The status line shows "Pass 4 · 68 % · step 4 of 5". Stopping (Restart, changing a setting,
leaving the piece) discards the pass under way.

The finished passes are one history entry, saved after every pass, with each step's visits, the
highest step reached and the step it ended on; the next ladder session of the piece (and **Practise
these measures**) starts on that step. A completed ladder opens the report: "Reached 68 % of 75 %"
(or "Not yet reached the first step"), stars over all passes, mistake hotspots summed over them, and
the last pass's timing. Turning the setting on or off applies at the next start; a run under way
keeps going as it is.

Before the first pass, the start step follows the piece's history as it is read or changed (a
deleted session no longer sets it). A note that reaches the app late is graded by its own time stamp
even after the next pass has begun: the earlier pass, its move, the saved entry and the report are
corrected, and a next pass already started at a tempo the corrected move no longer gives starts again
at the right one (or ends, if the ladder is now complete). Every late note of that pass corrects it
the same way, however often its move has changed already. History's accuracy for a ladder session is
first-try over completed events of all its passes.

### Practise in chunks

**Practise in chunks** (under More, wait mode only, off by default) splits the section into chunks
of two played measures, in performance order (an odd last measure joins the last chunk; three or
fewer measures are one chunk) (R12). The steps are chunk 1, then each next chunk alone and chunks
1 to it together. A step moves on after min(2, goal) clean passes in a row, the last step (the whole
section) after the goal; it never moves back. A session ends after 100 passes. The status line shows
"Chunk 3 of 7 · m. 1–4 · Pass 2" (passes per step); moving on shows only the finished pass. Restart
goes back to step 1. The report and stars cover every pass of the session, and History saves each
step's visits. Turning the setting on or off, or changing the section, hands or goal, applies at the
next start; a run already played keeps going as it is.

### Hands in turn

**Hands in turn** (under More, wait mode only, off by default) practises the section right hand,
then left hand, then both hands (R13). Each one-hand stage covers the same span of beats as the
both-hands section and moves on after min(2, goal) clean passes in a row; the both-hands stage needs
the goal. The other hand is not played. If either hand has no notes in the span, there is a single
both-hands stage and no stage text. Turning it on turns Practise in chunks off, and the other way
round. The hands chips show "In turn" while it is on; the chosen hand is kept for when it is turned
off. The status line shows "Right hand · 1 of 3 · Pass 2". The session is saved with both hands;
the report and stars cover every pass, and History saves each stage's visits. Restart, the 100-pass
limit and "applies at the next start" work as for chunks.

## Your own scores

**Import score** (under the score list) opens the system file picker; choose a MusicXML file
(`.musicxml`, `.xml`) or a compressed MusicXML file (`.mxl`) from the device or any document
provider (Downloads, Drive…).

- The content decides, not the name: the document must have a `score-partwise` or
  `score-timewise` root. Text must be UTF-8 or UTF-16 with a byte-order mark.
- Limits: 20 MB per file. For `.mxl`, at most 1000 entries and 20 MB unpacked in total; the score
  is the `rootfile` in `META-INF/container.xml`, else the first `.musicxml`/`.xml` file. An
  archive with a repeated entry name is refused.
- The app keeps its own copy in private app storage (as `.musicxml`; " 2", " 3"… if the name is
  taken). It does not keep access to the original: the permission is not persisted, and changing
  or deleting the original does not affect the copy.
- After an import, **Piece details** asks for both titles, composer, level and tags, prefilled
  from the file (its work or movement title and `<creator type="composer">`; "小星星 / Twinkle" fills
  both titles). Tags are chosen from the library's catalog facets (D12); a tag outside them is refused,
  and an old one is named and dropped on the next save. **Not now** keeps the prefilled details;
  **Details** next to an imported score edits them later. They are saved beside the copy
  (`<name>.musicxml.details.json`). Only scores imported before details existed (no such file) get
  them from their file silently. Saved details that cannot be read are kept: the library marks the
  piece "saved details unreadable" and a notice names it; the file's own details show until you save
  again, which first moves the unreadable file aside to `….details.json.unreadable`.
- **Remove** next to an imported score deletes only that copy, after you confirm; bundled scores
  cannot be removed. If something goes wrong the reason is shown under the import button and the current
  score and practice stay as they were.
- Imported scores never leave the device: they are not in the repository or the CI artifacts.

### Private scores (a lingshf/scores checkout)

In the library, **Add private scores folder…** opens the system folder picker; choose a local
checkout of the private `lingshf/scores` repo. Its pieces join the library and are read in place:
nothing is copied into the app, the repository or the CI artifacts. The app keeps read access to
that one folder (a persisted grant) and gives it up on **Change** or **Remove**.

- The checkout's `catalog.json` uses the library format, with each `file` relative to the checkout.
  Its levels and tag vocabulary must be the app's own.
- Only pieces whose source is `private` are accepted; none may reuse a built-in id or another
  private id, and every `file` must stay inside the checkout (no `..`, absolute paths or `\`).
  Any such piece rejects the whole private catalog, and the library says why.
- A piece whose file is missing is skipped. History and stars are kept under `private:<id>`.

## Practice history

Each finished practice (goal reached, or the 100-pass stop) is saved on the device: score, hands,
section, goal, passes, accuracy, wrong notes, date and duration. **Practice history** (the practice
screen's ⋯ menu, or the piece detail's) shows the open score's best accuracy per section and hand selection and its recent
sessions; **Delete** removes one session and **Clear all** (after confirming) every session of
that score. A wait-mode practice left after at least one completed pass (restart, another score,
setting or profile, closing the app) is saved too, as a partial report with its stars (R4.4); one
left before a completed pass is not saved. Removing an imported score also removes its history.

History is kept only in the app's private storage (`history.json`, at most 1000 sessions). It is
never uploaded, synced or backed up, and never part of CI artifacts. If the file cannot be read it
is renamed `history.json.unreadable` (`.unreadable-1`, `-2`, … if earlier copies exist; none is
overwritten) and a new history starts.

With profiles (D11) the list is `profiles.json` and each profile has its own `history-<id>.json`;
the old `history.json` moves to the first profile. A list that cannot be read is set aside the same
way and rebuilt with one profile per history file on disk (also when the list is missing but
histories exist), so no history is dropped. Deleting a profile saves the list without it first and
then removes its history; if either step fails the profile comes back with its history (listed on
disk again), and a crash in between only leaves an unlisted file, which is kept. A history set aside
while cleaning up after another profile's score deletion is reported then and when that profile is
next chosen. Each profile's history stays in memory from its first selection, so switching back never
re-reads its file over a save still in progress, and a deleted profile or score is never written
back by a late read.

Each profile's practice settings of each piece (AN31) are in `settings-<id>.json`, by history id,
written the same way (a temporary file replaces the old one; an unreadable file is set aside as
`.unreadable` and new settings start). A piece entry that cannot be read opens with the defaults, a
saved section the piece no longer has is dropped, and settings equal to the defaults are not stored.
The file goes with its profile.

## Fake piano (debug builds)

Debug APKs list **Fake piano (debug)** under Settings ▸ Piano, next to real devices. Pick it with **Use**
like a real piano; its card in the practice screen's Piano sheet (⋯ › Piano) can:

- **Play notes** / **Play with a mistake**: the current section played in time, chords as near
  simultaneous notes, optionally with a wrong neighbour note;
- **Fixture MIDI…**: play only the input of a shared practice fixture (`fixtures/practice`),
  with its pauses and resumes, against the score open now. The fixture's expected notes, section
  and goal are not loaded, so the results are not the fixture's; `FakePianoFixtureTest` is the
  fixture check. Tempo fixtures (`fixtures/tempo`) are checked by `TempoFixtureTest` and are not
  offered in this menu;
- **Unplug** / **Plug in**: the app shows the lost device, ignores late notes from the old
  connection (R2.3) and only reconnects when you pick it again;
- count the notes the app sends to it over MIDI (the demo) while it is connected and plugged in.

A running performance belongs to the connection it started on: disconnecting, unplugging or
picking the piano again stops it, so it never plays into a later connection.

The fake records the MIDI it receives (note-on/off, CC123 as "all off") exactly as a real piano's
MIDI in would get it; tests check this device's sound separately. Non-debuggable builds never
offer the fake; USB and Bluetooth paths are unchanged.

`FakePianoFixtureTest`, `FakePianoJourneyTest`, `DemoOutputJourneyTest`, `HistoryJourneyTest` and `TempoJourneyTest` drive the real screen, `AppCore` and
`MidiInput` with the fake on Robolectric (native graphics) and write screenshots to
`app/build/outputs/fake-piano-screenshots/`, which CI uploads as `fake-piano-screenshots`.

`EmulatorJourneyTest` (`app/src/androidTest`) runs the debug APK on a real emulator with the fake
piano: a wait-mode run (a pass with a mistake, then a clean pass to the goal report), a tempo run
with stamped early/late/missed/wrong notes checked in the report, and unplug/plug-in/re-pick. Its
screenshots go to `app/build/outputs/connected_android_test_additional_output/…/emulator-screenshots/`.

## Build and test

Needs JDK 17 and the Android SDK with NDK `27.2.12479018` and CMake `3.22.1`.

```sh
cd apps/android
./gradlew :core:score:test :core:input:test :core:practice:test   # shared fixtures, plain JVM
./gradlew :app:testDebugUnitTest                                   # app logic + Robolectric UI
./gradlew :app:assembleDebug                                       # APK, builds Verovio (slow first time)
./gradlew :app:connectedDebugAndroidTest                           # emulator journeys (needs a running emulator/device)
./gradlew ktlintCheck :app:lintDebug                               # Kotlin format + Android lint (ktlintFormat fixes)
"$ANDROID_HOME/ndk/27.2.12479018/toolchains/llvm/prebuilt/<host>/bin/clang-format" \
  --dry-run --Werror app/src/main/cpp/synth.cpp app/src/main/cpp/verovio_jni.cpp
```

Our own C++ is compiled with `-Wall -Wextra -Werror`; Verovio's sources are not reformatted or linted.

The first build downloads Verovio 6.4.1 into `apps/android/.verovio/` and compiles it (10–20 min).
CI: [`.github/workflows/android.yml`](../../.github/workflows/android.yml) caches the NDK, the
Verovio source and the native build, runs the format/lint gates and all tests, and uploads the
APK together with `THIRD_PARTY.md` and `licenses/`.
A separate `emulator` job boots an API 34 x86_64 `pixel_tablet` emulator (KVM, cached AVD
snapshot, 60 min timeout), runs `connectedDebugAndroidTest` and uploads `emulator-screenshots` and
`emulator-test-reports`. It does not gate the `build` job.

Engraved pages are kept between opens in the app's cache folder (`score/PageCache.kt`, at most
48 MB, least recently used out first). An entry is keyed by the Verovio version, the app build,
the engraving options (size, zoom) and the MusicXML as drawn (fingering included), so any change
engraves again; an entry that cannot be read back whole is removed and the piece engraved again.
Deleting an imported score clears the cache; pages engraved before the clear, or of a deleted score
still in memory, are never stored after it.
`PerfBenchmarkTest` measures opens cold, with the cache not read (`openFirstPageMs`, the budgeted
time), then each score again warm in as many rounds (`openWarmFirstPageMs`, reported with no budget).
Every open, cold or warm, starts settled: the UI idle, a GC and the memory peaks reset.

## Architecture

| Context | Code | Android dependency |
| --- | --- | --- |
| Score | `core/score` (`PerformanceScore`: expected events, played measures and tempo map from the MusicXML in performance order, R8; R1 from Verovio's timemap + MEI for other documents); `app/…/score` (Verovio JNI, SVG pages, note ids linked to R8 events) | core: none |
| Input | `core/input` (MIDI 1.0 byte stream and UMP decoding, R2); `app/…/input` (`MidiManager`, BLE scan, explicit connect, lost device) | core: none |
| Practice | `core/practice` (`PracticeSession`: wait mode, sections, passes, streak, report, R3–R5; `TempoSession`: tempo mode grading and timing stats, R6); `app/…/practice` (thread-safe wrappers) | core: none |
| Playback | `app/…/playback` (demo schedule: Verovio's notes placed in performance order and timed by the tempo map; Oboe synth in `cpp/synth.cpp`) | yes |
| UI | `app/…/ui` (Compose: score, keyboard, controls, input panel, report) | yes |

MIDI keys and on-screen keys go through the same `PracticeController.onKey` (D1); the UI only
shows Practice's results. Native libraries: `libverovio.so` (Verovio, LGPL, separate),
`libpianocoach_score.so` (thin JNI over Verovio's C API), `libpianocoach_audio.so` (Oboe synth).
Licenses and how to relink Verovio: [THIRD_PARTY.md](THIRD_PARTY.md); full license texts in
[`licenses/`](licenses/), also packed into the APK at `assets/licenses/` and shown in the app under
**About**, after the app name, version and "© 2026 lingshf. All rights reserved." Piano Coach itself
is proprietary (publisher: lingshf); there is no licence file granting rights to it.

The launcher icon is the adaptive `ic_launcher` (foreground, background and Android 13+ monochrome
layers as vector drawables in `res/drawable/`), converted from [`assets/brand/`](../../assets/brand/)
as its README says, with legacy PNGs in `res/mipmap-*dpi/` and a 512 px store icon
(`src/main/ic_launcher-playstore.png`) from `icon.svg`.
