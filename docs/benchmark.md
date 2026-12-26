# Competitor benchmark (December 2026)

How Piano Coach compares with the piano practice apps players already know, and what we should and should not
copy. Product/Design owns this page; it feeds the redesign in [ux.md](ux.md) and the ordered increments in
[backlog.md](backlog.md#redesign-programme-december-2026). Findings were gathered from public product pages,
manuals, help centres and store listings on 2026-12-15; a claim we could not confirm from a public source is
marked *unverified*, never guessed.

## Products

**Roland.** Piano Every Day was discontinued on 31 December 2022 and replaced by the **Roland Piano App**
([Roland support][roland-support], [Roland Piano App][roland-app]). Piano Partner 2 and Piano Designer still
appear on older compatibility lists; their current status is *unverified*. Roland Piano App is a free iOS/Android
companion for Bluetooth Roland home pianos:

- Remote control of the piano (sounds, transpose, split, key touch, ambience) ([Roland Piano App][roland-app]).
- Scores of the piano's built-in songs; slow the tempo and mute the left or right hand ([Roland Piano App][roland-app]).
- Visual metronome with time signature, tempo and accents; recorder for self-evaluation ([Roland Piano App][roland-app]).
- Activity timeline that "tracks your musical activities and reminds you what you need to work on next"
  ([Roland Piano App][roland-app]).
- **One Week Master**: learn a new piece step by step over seven days ([Roland Piano App][roland-app]).
- Flash cards, ear training and rhythm exercises ([Roland Piano App][roland-app], [Google Play][roland-play]).
- Auto-accompaniment (full band following left-hand chords) ([Roland Piano App][roland-app]).
- 300+ extra scores with a paid Roland Cloud membership ([Roland Piano App][roland-app]).
- Redesigned UI, marketed as "Scroll less. Play more.": "everything is right where you need it, with a direct
  layout and visual feedback" ([Roland Piano App][roland-app]).

**Yamaha Smart Pianist** (iOS/Android, Yamaha pianos) ([Yamaha][yamaha]):

- Built-in songs with scores and reference performances; one-hand playback and slower tempo.
- Opens commercially bought **PDF** scores; AI reads the score and generates a reference performance and, on some
  models, an accompaniment that follows chords, tempo and dynamics in rock, jazz or bossa nova styles.
- Audio recording managed song by song.
- **Challenge Mode**: scores accuracy and awards bronze/silver/gold medals per song.
- On CSP/P-S500 pianos, **Stream Lights** above the keys show the next notes and, in guide mode, wait for the
  correct keys. Features differ per piano model and connection; Bluetooth does not support audio recording.

**Casio Music Space** (Casio keyboards):

- Piano roll and keyboard view, pinch to change the visible key range ([Casio manual][casio-keyboard]).
- Tempo change and left/right part practice ([Casio manual][casio-keyboard]); A–B repeat ([Casio manual][casio-repeat]).
- Scoring: a live Perfect / Good / Miss timing judgement per note, a 0–100 score and five result levels
  ("Perfect!!" to "Keep trying!") with the count of each judgement ([Casio manual][casio-scoring]).

**Simply Piano** (Simply, formerly JoyTunes) ([Google Play][simply-play]):

- Microphone or MIDI input, instant feedback; courses from reading notes to both hands; 5 000+ songs.
- Personalised "5-Min Workouts", goals and progress tracking; up to 5 profiles per account.
- Subscription after a 7-day trial.

**Flowkey** (iOS, Android, web) ([Flowkey][flowkey], [devices][flowkey-devices]):

- **Wait Mode** ("listens to your playing and waits for you to hit the right notes"), Slow Motion, Loop, Select a
  Hand ([Flowkey][flowkey]).
- Pianist video and sheet music on the same screen; courses on theory, chords and reading ([Flowkey][flowkey]).
- Microphone or MIDI/Bluetooth input ([devices][flowkey-devices]).

**Skoove** (iOS/Android; lessons are app-only) ([platforms][skoove-platforms]):

- Guided lessons in Listen → Learn → Play steps with real-time feedback; the app "learns your weaknesses and plans
  the perfect next exercise" ([App Store][skoove-appstore], [Skoove][skoove]).
- Tempo adjustment in most lesson steps ([tempo][skoove-tempo]); USB/Bluetooth MIDI setup with key-range
  calibration ([connection][skoove-connect]).

**Piano Marvel** (web, iOS) ([practice mode][pm-practice], [play mode][pm-play], [SASR][pm-sasr]):

- **Practice Mode** follows the player at their own speed and shows right notes as they play; **Play Mode**
  assesses note and rhythm accuracy; the recommended sequence is Video → Practice → Play.
- Real sheet music only ("No bouncy dots or video game scrolly bars").
- **SASR** adaptive sight-reading tests tracked over time.
- Upload your own MusicXML with MIDI ([uploads][pm-uploads]); teacher collections.

**Synthesia** (Windows, Mac, iPad, Android tablets, Chromebooks) ([about][syn-about], [App Store][syn-appstore],
[features][syn-features]):

- Falling notes, sheet music or both; loads any MIDI or MusicXML file; 150 built-in songs.
- **Melody Practice** waits for the correct note; play each hand separately or together; "Synthesia will play the
  rest for you so you can focus on your goal".
- Loops, bookmarks, built-in metronome, finger hints, lighted keyboards; multi-track recorder since 2021.

**Playground Sessions** (iOS, Android, Mac, Windows) ([site][pgs-site], [Google Play][pgs-play]):

- Real-time colour feedback on the score: right note green, wrong note red, wrong timing pink ([site][pgs-site]).
- Loop tricky sections, start slow and raise the tempo, metronome ([site][pgs-site]).
- Studio backing tracks ("play with the band & orchestra"), adaptive "smart sessions", video lessons
  ([Google Play][pgs-play]).
- Points, rewards, levels and achievements; a dashboard of accuracy over time and recent songs ([Google Play][pgs-play],
  [site][pgs-site]).

## Feature matrix

Yes = in the cited source; Part = limited (noted); No = not in the cited feature lists or store listing on 2026-12-15 (not proof of absence); ? = *unverified* (no public source found). Piano Coach reflects `main`
on 2026-12-15 (see [backlog](backlog.md)); "Apple gap" means the Apple app has not shipped it yet.

| Feature | Roland Piano App | Yamaha Smart Pianist | Casio Music Space | Simply Piano | Flowkey | Skoove | Piano Marvel | Synthesia | Playground | **Piano Coach** |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| MIDI input (USB/BLE) | BLE (Roland only) | Yes (Yamaha only) | Yes (Casio) | Yes | Yes | Yes | Yes | Yes | Yes | **Yes** (any MIDI piano) |
| Microphone input (acoustic) | No | No | No | Yes | Yes | Yes | ? | No | Yes | **No** |
| Sheet music | Yes | Yes | Part (roll first) | Yes | Yes | Yes | Yes | Yes | Yes | **Yes** (Verovio) |
| Falling notes / piano roll | No | No | Yes | Part | No | No | No (by design) | Yes | No | **No** |
| Score follows the player | ? | ? | ? | ? | Yes | ? | Yes | Yes | ? | **Yes** (D10) |
| Wait mode | ? | Part (Stream Lights models) | ? | ? | Yes | ? | Yes | Yes | ? | **Yes** |
| Tempo / play-along mode with timing | ? | Yes (Challenge) | Yes | Yes | Part | Yes | Yes | Yes | Yes | **Yes** (R6) |
| Slow tempo | Yes | Yes | Yes | ? | Yes | Yes | Yes | Yes | Yes | **Yes** 50–120 % |
| Hands separately | Yes (mute) | Yes | Yes | Yes | Yes | ? | ? | Yes | ? | **Yes** |
| App plays the other hand | Yes (mute = other plays) | Yes | Yes | ? | ? | ? | ? | Yes | ? | **No** (other hand silent) |
| Loop / A–B section | ? | ? | Yes | ? | Yes | ? | ? | Yes (+ bookmarks) | Yes | **Part** (section in settings, not on the score) |
| Metronome | Yes (visual) | ? | ? | ? | ? | ? | ? | Yes | Yes | **Yes** (audio, R14) |
| Count-in | ? | ? | ? | ? | ? | ? | ? | ? | ? | **Yes** |
| Live right/wrong colour on notes | ? | ? | Yes (Perfect/Good/Miss) | ? | ? | ? | Yes | ? | Yes (green/red/pink) | **Part** (current-note highlight; wrong notes only in text) |
| Score / grade per run | ? | Medals | 0–100 | Yes | ? | Yes | Yes | Yes | Yes | **Yes** (stars R9) |
| Mistakes by measure | ? | ? | ? | ? | ? | ? | ? | ? | ? | **Yes** (R10 hotspots) |
| Recording / playback of own playing | Yes | Yes (audio) | Yes | ? | ? | ? | ? | Yes | ? | **Yes** (MIDI takes, export; Apple has it) |
| Accompaniment / backing tracks | Yes (auto-acc.) | Yes (from PDF) | ? | ? | No | ? | ? | No | Yes | **No** |
| Lessons / courses | Part (One Week Master) | No | No | Yes | Yes | Yes | Yes | No | Yes | **No** |
| Sight-reading training | ? | No | No | Part | ? | ? | Yes (SASR) | Part | ? | **Part** (Android AN50 doing) |
| Rhythm training | Yes | No | No | ? | ? | ? | ? | No | ? | **Yes** (W, AN; Apple gap) |
| Note reading / flash cards | Yes | No | No | Yes | ? | Yes | ? | No | ? | **Yes** |
| Ear training | Yes | No | No | ? | ? | Yes | ? | No | ? | **Yes** (W, AN; Apple gap) |
| Scales and technique | ? | No | No | ? | ? | ? | Yes | No | ? | **Yes** (W, AN; Apple gap) |
| Daily plan / adaptive session | Yes (activity timeline) | No | No | Yes (5-min workouts) | No | Yes | ? | No | Yes (smart sessions) | **No** (P21 todo) |
| Streaks, points, badges | ? | Medals | No | Yes | ? | ? | ? | Part | Yes | **Part** (daily goal, days, streak count) |
| Practice history / statistics | Yes (timeline) | Part (recordings) | No | Yes | ? | ? | Yes | Part | Yes (dashboard) | **Yes** (History) |
| Profiles | ? | No | No | Yes (5) | ? | ? | ? | No | ? | **Yes** (6, local) |
| Import own scores | No | Yes (PDF) | Yes (MIDI) | No | No | No | Yes (MusicXML+MIDI) | Yes (MIDI, MusicXML) | No | **Yes** (MusicXML; Windows also PDF/image OMR) |
| Finger numbers | ? | ? | ? | ? | ? | ? | ? | Yes (hints) | ? | **Yes** (fingering.md) |
| On-screen / guide keyboard | ? | Stream Lights | Yes | ? | ? | ? | ? | Yes (+ key lights) | ? | **Yes** (no next-key guide) |
| Guided first-run (device, test) | ? | ? | ? | ? | ? | Yes (calibration) | ? | ? | ? | **No** |
| Desktop app | No | No | No | No | Web | No | Web | Yes | Yes | **Yes** (Windows, Mac) |
| Works offline, no account | ? | ? | ? | ? | ? | ? | ? | ? | ? | **Yes** |
| Price | Free (+ paid Roland Cloud) | ? | ? | Subscription (7-day trial) | ? | ? | ? | ? | ? | — |

## Common UI patterns

1. **The score is the screen.** Roland's redesign is marketed as "Scroll less. Play more." with "everything right
   where you need it" ([Roland Piano App][roland-app]); a thin top bar and one bottom toolbar around a large score is
   our reading of the store screenshots, *unverified* as a stated design rule.
2. **Controls on the practice screen, not in a dialog.** Tempo, hands, loop and metronome are offered while
   practising (Synthesia loops and metronome, Flowkey Slow Motion, Loop and Select a Hand, Playground loop and
   tempo); that they sit in one toolbar row is *unverified*. Our settings live on the detail page and
   in a chip that pauses practice.
3. **Loop by selecting on the music.** A–B or a drag over measures (Casio, Synthesia bookmarks, Flowkey loop,
   Playground loop) instead of typing measure numbers.
4. **Feedback on the note itself.** Colour on the played note (Playground green/red/pink, Casio
   Perfect/Good/Miss) and a calm summary after the run; numbers live behind a "details" fold.
5. **The other hand keeps playing.** Muting a hand means the app plays it (Roland, Yamaha, Synthesia), so the music
   stays whole and the player keeps time.
6. **Guide keys.** The next keys light up on the on-screen keyboard or on real key lights (Synthesia, Yamaha
   Stream Lights).
7. **A plan for today.** A home screen with the next thing to do (Roland activity timeline and One Week Master,
   Simply 5-min workouts, Skoove's planned next exercise, Playground smart sessions), not a list of tools.
8. **Results as a short story.** One headline (stars, medal, 0–100), one or two insights, and the next action
   (again, practise the weak bars). Raw event lists are hidden.
9. **One-language chrome.** Observed in the store listings reviewed: the UI is in one language and only content
   (song titles) may be multilingual; *unverified* per product.
10. **Short onboarding.** Connect the piano, play keys to confirm, then the first piece (Skoove's USB/Bluetooth
    setup with key-range calibration, [connection][skoove-connect]; other apps *unverified*).

## What we take, and what we leave

- **Take:** patterns 1–4 and 6–10. Pattern 5 (the app plays the other hand) changes R13.3 and D8 and waits for the
  user (gap G-L1). The rest are the basis of the redesign in [ux.md](ux.md) and the UX and PF increments in the
  backlog.
- **Our own rule:** engraved pages are kept on disk between opens and the open budget is judged on a cold open
  ([ux.md](ux.md#stability-and-performance)); how the products above cache scores was not reviewed.
- **Our own rule, not a pattern above:** a zoom shows at once, the engraved page scaled about the current system,
  and the sharp re-engraved pages replace it in the background without moving the current note
  ([ux.md](ux.md#stability-and-performance)); how the products above handle zoom was not reviewed.
- **Keep our differences:** real engraved sheet music (Piano Marvel's position), any MIDI piano rather than one
  brand, your own MusicXML, offline with no account, local profiles, precise R6 timing and R10 hotspots, takes as
  MIDI, desktop and tablet first.
- **Leave unless the user decides otherwise** (they change what the product is; see the gap analysis in the
  backlog): video lessons and courses, falling-note view, microphone input for acoustic pianos, backing tracks and
  auto-accompaniment, the app playing the other hand (pattern 5), points/badges/leaderboards, accounts and cloud
  sync. Piano remote settings (G-L8) are not a meaning change; they wait for the FP-10 device checks.

## Sources

[roland-app]: https://in.roland.com/products/roland_piano_app/
[roland-play]: https://play.google.com/store/apps/details?id=jp.co.roland.RolandPianoApp&hl=en
[roland-support]: https://support.roland.com/hc/en-us/articles/4407290815387-Piano-General-Supported-Apps
[yamaha]: https://asia-oceania.yamaha.com/en/musical-instruments/pianos/products/apps/smart-pianist/
[casio-keyboard]: https://web.casio.com/app/en/music_space/manual/WBSPSYuxerupax.html
[casio-scoring]: https://web.casio.com/app/en/music_space/manual/WBSPSYazmniuoc.html
[casio-repeat]: https://web.casio.com/app/en/music_space/manual/WBSPSYwbdrwsvo.html
[simply-play]: https://play.google.com/store/apps/details?id=com.joytunes.simplypiano&hl=en-US
[flowkey]: https://www.flowkey.com/en
[flowkey-devices]: https://help.flowkey.com/en/articles/650972-which-devices-are-compatible-with-flowkey
[skoove]: https://www.skoove.com/en/
[skoove-appstore]: https://apps.apple.com/de/app/skoove-learn-to-play-piano/id1160668178?l=en
[skoove-platforms]: https://help.skoove.com/en/articles/5417612-is-skoove-available-as-an-ios-or-android-app
[skoove-tempo]: https://help.skoove.com/en/articles/5421914-can-i-adjust-the-tempo-of-the-pieces-on-skoove
[skoove-connect]: https://help.skoove.com/en/articles/7135188-how-do-i-connect-my-piano-keyboard-with-the-device
[pm-practice]: https://pianomarvel.com/en/feature/practice-mode
[pm-play]: https://pianomarvel.com/en/feature/play-mode
[pm-sasr]: https://pianomarvel.com/en/feature/sasr
[pm-uploads]: https://pianomarvel.com/uploads/documentation
[syn-about]: https://synthesia.app/about
[syn-appstore]: https://apps.apple.com/bn/app/synthesia/id579518445
[syn-features]: https://ws.synthesia.app/
[pgs-site]: https://www.playgroundsessions.com/
[pgs-play]: https://play.google.com/store/apps/details?id=com.playgroundsessions&hl=en-GB

- Roland: [Roland Piano App][roland-app] · [Google Play][roland-play] · [supported apps / Piano Every Day end][roland-support]
- Yamaha: [Smart Pianist][yamaha]
- Casio: [keyboard view][casio-keyboard] · [scoring][casio-scoring] · [playback and A–B loop][casio-repeat]
- Simply Piano: [Google Play][simply-play]
- Flowkey: [features][flowkey] · [devices][flowkey-devices]
- Skoove: [site][skoove] · [App Store][skoove-appstore] · [platforms][skoove-platforms] · [tempo][skoove-tempo] ·
  [connection][skoove-connect]
- Piano Marvel: [practice mode][pm-practice] · [play mode][pm-play] · [SASR][pm-sasr] · [uploads][pm-uploads]
- Synthesia: [about][syn-about] · [App Store][syn-appstore] · [features][syn-features]
- Playground Sessions: [site][pgs-site] · [Google Play][pgs-play]
