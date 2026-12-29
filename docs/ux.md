# Piano Coach UX

How the apps look and talk to the player, on every platform. The rules behind it are D11 and D12 in
[domain.md](domain.md) (profiles, stars, library) and R9 in [matching rules](../spec/matching-rules.md);
this page covers layout and wording only. Each platform follows its own system conventions within it.

## Principle

Piano Coach is for adult and general learners, not designed for children. **Beautiful, simple and easy to use
matter most.**

- Calm, modern, native look: restrained colour (one accent plus neutrals), clear typography, generous whitespace.
- No cartoon art, playful copy or emoji in labels. Wording is short, plain and neutral.
- Platform-standard controls and touch targets (44 pt iOS, 48 dp Android, WinUI defaults); no oversized buttons
  as a rule.
- One task per screen. A control the player does not need right now is not on screen; it lives one tap away
  (popover, sheet, menu) or in Settings.


## Navigation

Redesign of December 2026: the mockups, flows and benchmark are in
[design/redesign-2026-12](design/redesign-2026-12/flows.md) and [benchmark.md](benchmark.md); the ordered work is in
[backlog.md](backlog.md#redesign-programme-december-2026). Mockup images show the intended layout and wording; this
page is the rule when they differ.

Top level: **Home**, **Library**, **History**, with **Settings** at the bottom of the navigation. Every screen shows,
top right, a piano status pill ("FP-10", tap: reconnect popover) and the profile avatar (tap: switch profile).

| Screen | Contents |
| --- | --- |
| Home | **Continue** card with the next-step suggestion and **Start**; Today (goal ring, streak, week); recent pieces; a compact row of drill tiles (see Home) |
| Library | Search, level picker, **Filters** button with the facet popover, active filter chips, sort, list of pieces; **+** (import) in the Library header (see Library (layout)) |
| Piece page | Titles, tags, best stars, the score with a draggable section, the practice card (hands, section, mode, tempo, **More**), **Start**, **Listen**, ⋯, trouble spots (see Piece page) |
| Practice | Focused practice screen (below) |
| Report | Stars and a one-line headline, metric tiles, a measure strip with the **Most mistakes** list, the score with coloured notes, take actions, and the **Next** column with exactly the three actions of [report-completion.md](report-completion.md) (**Again**, **Practise these measures** when offered, **Back**); no Close and no swipe-away (see Report) |
| History | Week/month/all, four metrics, daily-minutes chart, per-piece progress (see History) |
| Settings | Piano, Practice, Display, Profiles, Score tools, About (see Settings) |

Flow: Home or Library → Piece page → Practice → Report → Piece page. Continuing the last piece takes at most
2 taps from launch (Home → **Start** on the Continue card is 1).

```mermaid
flowchart TD
  A[Launch] --> B{Piano connected?}
  B -- no, first run --> C[Connect and test key]
  B -- yes --> D[Home]
  C --> D
  D -- Continue --> F[Practice screen]
  D --> E[Library]
  E --> G[Piece page]
  G --> H[Choose hands, section, mode, tempo]
  H --> F
  F --> I[Play: notes coloured live]
  I --> J[Report]
  J -- Again --> F
  J -- Practise these measures --> F
  J -- Back --> G
```

## Language

- **One language for the app chrome.** Labels, buttons, headings, messages and reports use the app language only
  (Chinese or English, from the system). No "Practice 练习" style double labels.
- **Content stays bilingual.** Piece titles and composers show both languages as in Library "Titles"; that is the only
  place two languages appear together.
- **Fixed names follow the app language.** Level names (D12, "启蒙" / "Starter") and the "未分级" / "Unrated" shelf
  show the app language's name only; domain.md lists both names as the pair, not as one label.
- Numbers use the locale's format; measures are "第 9–12 小节" / "m. 9–12".

## Practice settings

Hands (left, right, both), section (whole piece or a measure range), mode (wait or tempo) and tempo (presets 50/75/90/100 %
and a slider) are the four main settings. They are on the piece page's practice card and, during practice, on the
practice toolbar (the tempo popover has the presets, the slider and a beats-per-minute box). **More** holds only what
the toolbar does not, with no duplicates: score display, mode, rhythm only, tempo ladder, practise in chunks, hands in
turn, goal and metronome.
The count-in has no setting (R14): tempo mode always counts in one bar, and the tempo popover shows it as a read-only
line. Hands, section, tempo, ladder, chunks, hands in turn and metronome are saved per piece and profile; mode and goal
are global (A32/W33/AN31).

- **Section from the score.** Tap a measure to select it; drag across measures, or shift-tap, to extend; drag the A or
  B handle to adjust. The section shows as a chip ("第 9–12 小节 ×"); × returns to the whole piece. This works the
  same on the piece page and the practice screen. Mistake hotspots are lightly tinted on the piece page's score. In a
  score with repeats or jumps (R8.10) a tap gives `fromOccurrence` 1 unless the player picks a later time from the
  measure's menu, and the chip names it ("第 5 小节（第 2 次）" / "m. 5 (time 2)"); a drag follows performance order.
- **When changes apply.** One rule per setting; the toolbar never changes the note being played. These follow the
  accepted Windows behaviour (M0 #112 R1, `FakePianoE2E.ps1` "settings changed mid-pass never drop the pass") and R11.5,
  R12.6, R13.5, R14.7:

  | Setting | Where | Applies | Pauses |
  | --- | --- | --- | --- |
  | Goal | More | Plain wait session: at once (the streak and position are kept, M0 #112 R1). With chunks or hands in turn: the next start, with "下次开始生效" / "Applies at next start" (R12.6, R13.5; M0 #163 R1). Tempo mode has no goal: the goal control is hidden there, as on Windows today | yes (sheet) |
  | Hands, section, tempo | Toolbar popover | Plain wait session: from the next pass, with "下一遍生效" / "Applies next pass" in the status line. Plain tempo run: the next run. With a ladder, chunks or hands in turn: the next start (R11.5, R12.6, R13.5). While hands in turn is on, the hands control reads "轮流" / "In turn" and cannot be changed; the saved choice comes back when hands in turn is turned off (R13.2) | no |
  | Metronome | More | The next start or Restart (R14.5, R14.7); in a running tempo ladder, its next count-in (R14.7) | yes (sheet) |
  | Mode | More; piece page (global) | From the next pass, with "下一遍生效" / "Applies next pass", on every platform (a plain tempo run: the next run) | yes (sheet) |
  | Tempo ladder, chunks, hands in turn | More | The next start of the session (R11.5, R12.6, R13.5). A ladder change never alters the rung being played; it waits for the next start | yes (sheet) |

  Every popover also offers **现在重新开始** / **Restart now** (Restart, D10, with the new settings). After any popover or
  sheet closes, the next played note goes to Practice as usual (no lost input, W37). The keys **[** and **]**, which set the
  section's start or end at the current measure, restart at once with the new section; they do not wait for the next pass.
  Open spec point (no meaning change): R10.8 and R11.5 say "next start"; for plain wait mode the accepted behaviour is
  "next pass", and the spec wording should say so (backlog SP-1).
- **Mode explanation.** Under the mode choice, one line: wait "等你弹对再往下走" ("Waits for the right notes"), tempo
  "按节拍往下走，评节奏" ("Moves at the tempo and grades timing").
- **Proposed, pending the user's decision:** a toggle "另一只手由钢琴弹出" ("Piano plays the other hand"). Today one-hand
  practice and hands in turn do not play the other hand (R13.3); this toggle would change that and is not built until
  the user decides (backlog G-L1).

## Practice screen

![Practice screen](design/redesign-2026-12/practice.png)

- **Top bar** (≤ 48 px/pt/dp): back, title · section, the current mode label ("等待模式" / "Wait mode", "跟拍模式" /
  "Tempo mode", "只练节奏" / "Rhythm only"; the running pass's mode, so a change in **More** shows from the next pass),
  piano status pill. No menu here: the only ⋯ is on the toolbar. The pill names the piano and its input status: "已连接 ·
  还没收到音符" / "Connected · no notes received yet" until the first note arrives after connecting, then "已连接 ·
  收到音符" / "Connected · notes received". Connected alone is not shown as proof that key presses reach the app. Tapping
  the pill opens its popover (status, input status, **重新连接** / **Reconnect**, **选择设备** / **Choose device**, which
  opens the connection settings). In a narrow window the top bar stays one line and cuts no text off: it drops, one
  step at a time and only as far as needed, the pill's device name, the profile button's name, the label of **回到练习**
  / **Back to practice** (its icon stays) and last the pill's status text (the dot and chevron stay). The full status
  stays in the pill's accessible name, tooltip and popover; the title keeps room and trims.
- **Score** fills the rest: at least 75 % of a 1280×800 window with a piano connected. Without a piano the on-screen
  keyboard may take space (the score keeps at least 60 %), and one click on the keyboard toggle hides it and restores
  75 %. Follow keeps the current measure and the next system visible (D10); after the player scrolls away, a
  "跟随" (Follow) button appears.
- **Live note colours.** Each played expected note of the practised hands, inside the section, turns green (correct)
  or, in tempo mode only, amber (early or late); a wrong note shows a red mark at its place; the current measure is
  tinted; the section has A and B handles. Notes of the hand not being practised and notes outside the section stay
  in the normal ink. A small legend sits in the score's bottom-left corner (wait mode: 正确 / 弹错; tempo mode adds
  早或晚) and can be hidden in ⋯. Colours are never the only signal: the report and status line say the same in words.
  Colours reset when a new pass starts.
- **Bottom toolbar** (≤ 56), exactly these 8 controls: play/pause, restart | hands, tempo (shows "75 %"; its popover
  has presets, BPM and a read-only "预备拍 1 小节" / "Count-in 1 bar" line whenever a count-in is played: tempo mode, or wait mode with the metronome on (R14.5); the metronome is in **More**, R14),
  section ("9–12"; tap to clear or adjust), demo | keyboard toggle, ⋯ (zoom, legend, **More** settings, End). The
  centre shows status text, not a control: "第 2 遍 · 连续弹对 1 遍（目标 3）· 第 10 小节" / "Pass 2 · clean streak 1 of 3 ·
  m. 10", with a second line for "下一遍生效" or the ladder or chunk step.
- **What counts.** "Persistent practice controls" are the 8 toolbar controls; the top bar's back button and status
  pill are navigation and status and are not counted; the mode label is status text, not a control. Layout tests count
  the toolbar, and separately check that the top bar has only back and the pill as controls. Today's Windows E2E (`FakePianoE2E.ps1:563`) counts back and the visible toolbar
  buttons together, at most 8; UX-1 changes that check to this definition. The on-screen keyboard is hidden by default
  when a piano is connected.
- Errors and notices are a transient banner, never a permanent panel (see Stability and performance).
- A finished practice opens the report. Shortcuts where there is a keyboard: Space play/pause, R restart, D demo,
  H hands, T tempo, [ ] section, M metronome, Esc back. M follows the Metronome row of "When changes apply": it opens
  **More** with the metronome switch focused (practice pauses), and the change shows "下次开始生效" / "Applies at next
  start". Animations stay still with the system's reduce-motion setting.
- **Phone.** Landscape uses the same 8-control toolbar with icons only (labels in tooltips and accessibility names).
  Portrait uses the same icon toolbar too (landscape is recommended); the piece page keeps **Start** sticky at the
  bottom.

![Tempo popover, dark theme](design/redesign-2026-12/practice-dark.png)

## Home

![Home](design/redesign-2026-12/home.png)

- **Continue card** (largest item): the last piece's titles, level, key, best stars, a score thumbnail and a
  **下一步建议** (next step) box, for example "右手 · 第 9–12 小节 · 75 %" with its reason in one line ("上次这里错了 4 次").
  **Start** practises the suggestion; **换一首** / **Choose another** opens the Library. The suggestion is the last session's settings with
  its section replaced by its Practise these measures range (R10) when it had one; otherwise the last settings unchanged.
  It never invents a new rule and never changes settings until Start.
- **Today:** a ring with minutes against the daily goal (D11), the streak of practice days and seven bars for this week.
- **Recent pieces:** up to 4 cards (thumbnail, titles, stars, last practised).
- **Drills:** one row of compact tiles for the drills the platform has (Note reading, Finding keys 找键, Rhythm, Play
  it back, Scales, Intervals, Sight-reading), not full-width rows. Each tile keeps its last-set line (for example
  "92 % · 1.4 秒") and opens that drill. Performance is not a drill tile; it starts from the piece page.
- Empty state (no history): "从曲库选一首开始" with **打开曲库**.

## Library (layout)

![Library](design/redesign-2026-12/library.png)

The catalog rules are in Library below; this is the layout.

- Search box with the placeholder "搜索曲名、作曲家或拼音（mlh = 茉莉花）" ("Search a title, composer or pinyin (mlh =
  Jasmine Flower)"), the level picker and a **筛选** (Filters) button with a count badge. The level picker's segments
  are 全部 (All) and the levels 1–6 with their names ("1 启蒙" / "1 Starter"); a **未分级** (Unrated) segment appears
  only while an imported piece has no level. The Filters button opens a popover with the facet chips (period, type,
  origin, skill, length); facet chips are not all shown on the page. The length chips read 短/中/长 (Short/Medium/Long),
  with the range ("短（< 1 分钟）" / "Short (< 1 min)") in their tooltip and accessible name.
- The level picker is on its own line under the bar; under it, the active filters appear as removable chips (×
  removes that one), left-aligned, followed by the count. In a narrow window the level segments wrap onto more lines
  and the bar's buttons move under the search box, so nothing is clipped. The selected level, the selected chips in the
  popover and the active chips are the standard control's selected or accent style: an accent fill with text on accent
  in light and dark (the fill ≥ 3:1 on every background, its text ≥ 4.5:1 on the fill), the system highlight in high
  contrast, so selection never rests on a text colour alone.
- Sort menu (level, title, recently practised). The pieces are a list of rows (see Library below); the mockup's card
  grid (score thumbnail, both titles, composer, level and key tags, best stars) is deferred to backlog UX-9. Import is
  the **+** menu in the Library header (MusicXML, or a photo or PDF), not a top-bar **导入** button.

## Piece page

![Piece page](design/redesign-2026-12/piece.png)

- Left: titles, composer, tags, best stars, the score (section selection as in Practice settings) and a
  **容易错的地方** (trouble spots) card listing the 1–3 hotspot measures over all saved sessions ("第 10 小节 · 4") with
  one **练这几小节** (Practise these measures) action: it sets the section to their R10.7 range and keeps the piece's
  current hands (R10.7, the cumulative view).
- Right: the practice card (hands segmented control, section chip with × to clear, mode with its explanation line,
  for wait mode "等你弹对再往下走", tempo slider with BPM and the presets 50/75/90/100, **更多**), a large **开始练习**
  (Start), then **试听** (Listen), **演奏一遍** (Perform, where P20 exists) and ⋯ (quick fix, open in
  MuseScore/Audiveris, save as, delete).
- Windows today (first pass toward this layout): the header card holds the actions in this order: **开始练习** / **Start
  practice** (the accent button, the primary action), **试听** / **Listen** (a standard button, secondary playback),
  **演奏一遍** and ⋯; under them the mode choice **等待模式** / **Wait mode** and **跟拍模式** / **Tempo mode** with its
  explanation line. This is the same global mode setting as **More**'s mode box (saved the same way, same "When changes
  apply" row), so **More** on the piece page does not repeat it. With rhythm only on, the choice shows tempo and the
  line says rhythm only; picking wait turns rhythm only off, as in **More**. Tab order: Start practice, Listen, Perform,
  ⋯, mode.
- The whole card is visible without scrolling at 1280×800 and on iPad landscape.

## Report

![Report](design/redesign-2026-12/report.png)

Actions and range keep [report-completion.md](report-completion.md) and R10; this is the layout. The top bar's back
arrow, the system back gesture and Esc are the **返回** (Back) action, not a fourth way out (report-completion AC1).

- **Headline:** stars and one sentence that compares or points the way: "很好，比上次多一颗星", "还差一点：第 10 小节的右手",
  "全部弹对". Built from the counts already in the report, never new grading.
- **Tiles:** 准确 (accuracy, "48 个音里错 4 个"), 节奏 (tempo mode only: on-time share and mean offset), 遍数 (wait mode:
  passes and clean streak; tempo mode: "1 遍", no streak, R6), 用时 (time and today's total). Wait mode shows three
  tiles, tempo mode four.
- **Measure strip and Most mistakes:** one cell per section measure (performance order, written number shown), tinted
  by its mistake count; tap scrolls the score to it. Beside it the **Most mistakes** list (R10.6) names the 1–3 hotspot
  measures in rank order with their counts ("第 10 小节 · 4" / "m. 10 · 4"); they are also outlined in the strip and
  tinted on the score. The score below shows the pass's coloured notes.
- **Take actions** (P17 where it exists): **听我弹的**, **和示范对比**, **保留这次**. They stay on the report and are not
  ways out. **详细数据** folds out the existing per-note/timing data; it is closed by default.
- **Next column:** exactly the three actions of report-completion.md: **再来一次** (Again, primary), **只练第 9–12 小节**
  (Practise these measures, the R10.7 range, only when offered) and **返回** (Back, to the piece page). Example: section
  9–16 with mistakes in m. 10 (4) and m. 11 (2) gives hotspots 10–11 and, with one measure of context on each side,
  **只练第 9–12 小节**. No Close and no swipe-away. A "这首曲子" card shows the best stars and the time practised.
  A fourth "Raise tempo" action is not part of this design: it would change the report-completion contract (backlog
  G-S6).

## History (layout)

![History](design/redesign-2026-12/history.png)

- Week / month / all segmented control; four metrics (time, practice days and streak, new stars, average accuracy);
  a daily-minutes bar chart with a dashed daily-goal line; a piece table (best stars, recent, its 1–3 most-missed
  measures with one **练这几小节** action: the R10.7 range with the piece's current hands). Session rows and delete keep
  their current rules (R4.4).

## Settings (layout)

![Settings](design/redesign-2026-12/settings.png)

- Sub-navigation: 钢琴 (Piano), 练习 (Practice), 显示 (Display), 用户 (Profiles), 曲谱工具 (Score tools), 关于 (About).
- **Piano:** the connected device with its connection type and **断开**, the input picker, demo output (钢琴/电脑, within
  D8), **测试连接** (play a key, see it named).
- **Practice:** daily goal and hide the on-screen keyboard when a piano is connected. There is no count-in setting
  (R14) and no follow switch: the score always follows (D10).
- **Display:** theme (system, light, dark), fingering, note colours legend, default zoom.

## First run

![First run](design/redesign-2026-12/onboarding.png)

Three steps, each skippable: 1. find the piano (USB or Bluetooth list, explicit pick, D5); 2. "弹一个键" and the app
answers "收到了：中央 C"; 3. done, to Home. **没有钢琴，先用屏幕键盘** goes to Home with the on-screen keyboard. It runs once
per device and again from Settings ▸ Piano ▸ 测试连接.

## Stability and performance

The player must never see a hang or lose work. These are product rules; budgets are enforced in CI (backlog ST items).

| State | What the player sees | Rule |
| --- | --- | --- |
| Opening a piece | The first page within 1 s, measured cold (no kept pages), the rest filling in; an open with kept pages is reported and never blocks the UI over 100 ms | Never a blank or frozen window; a spinner only after 300 ms |
| Page turn, zoom | Within 100 ms | Layout off the UI thread; no UI-thread block over 100 ms anywhere |
| Note feedback | Colour and cursor within 20 ms of the note | Measured note-to-draw in CI, median and p95 |
| Load error or timeout (10 s) | "这首曲子打不开：<cause>" / "Can't open this piece: <cause>" with **重试** / **Try again** and **返回** / **Back** | Never a crash; the library stays usable |
| Piano lost | Practice pauses; banner "钢琴断开了，练习已暂停。位置保留在第 10 小节。" / "Piano disconnected — practice paused. Position kept at m. 10." with **重新连接** / **Reconnect** and **用屏幕键盘继续** / **Continue with screen keyboard**; the pill shows "正在重新连接…" / "Reconnecting…" | Pass, streak and position are kept; reconnect never swaps devices (D5); Space resumes |
| Demo output fault | As D8: falls back to device audio with a notice | Never silent, all notes released |
| Bad imported file | Import error naming the cause (R8.3) | Never practised in a guessed order |
| App backgrounded or closed | Practice pauses; finished passes saved (R4.4) | Reopening never shows a half-drawn screen |

- **Kept pages.** Engraved pages may be kept on disk between opens, keyed by the score as drawn, the engraving options (size, zoom, view width), the engraver version and the app build, so any change engraves again. They live only in the platform's cache folder (never backed up or uploaded, D4), are size-bounded with the least recently used dropped first, fall back to a fresh engrave when damaged, and are removed when their imported score is deleted.

![Piano disconnected](design/redesign-2026-12/disconnected.png)

```mermaid
stateDiagram-v2
  [*] --> Loading
  Loading --> Ready: score shown < 1 s
  Loading --> LoadError: timeout or bad file
  LoadError --> Loading: Try again
  LoadError --> [*]: Back
  Ready --> Playing: Play (wait mode, metronome off)
  Ready --> CountIn: Play (tempo mode, or metronome on)
  CountIn --> Playing
  Playing --> Paused: Space / controls
  Paused --> Playing: Space
  Paused --> Report: End
  Playing --> Disconnected: piano lost
  Disconnected --> Paused: reconnected
  Disconnected --> Playing: use screen keyboard
  Playing --> PassDone: end of section
  PassDone --> Playing: next pass
  PassDone --> Report: goal or last pass
  Report --> [*]
```

## Platforms

| Platform | Navigation | Secondary controls |
| --- | --- | --- |
| Windows | NavigationView (left), CommandBar on practice | Flyout, ContentDialog only for destructive confirmation |
| iPad | NavigationSplitView sidebar, toolbar | Popover; sheet for import and settings |
| Android phone (< 600 dp) | Bottom NavigationBar; practice is full screen | ModalBottomSheet |
| Android tablet (≥ 600 dp; ≥ 840 dp expanded) | NavigationRail | Bottom sheet or side sheet |

Existing AutomationIds, testTags and accessibility identifiers are kept or renamed in the same change as their tests.

## Profiles

- **Start.** One profile opens straight to Home. Two or more show a picker with avatars and nicknames.
- **Profile.** A nickname and an avatar (initials or a simple abstract picture; no cartoon animals). Never a real name,
  birthday, e-mail or photo. Up to 6 per device.
- **Managing profiles** lives in Settings: add, rename, delete (asks again and names what is deleted). Every profile
  sees the same app; there are no kid, adult or parent modes.
- **Switching** from the avatar on any screen; switching never shows another profile's history or stars.

## Library

The catalog and its rules are D12 in [domain.md](domain.md); the data is `fixtures/library/catalog.json`.

- **Titles.** Every card and list row shows both titles: the title in the app's language large, the other one
  smaller underneath (for example "茉莉花" over "Jasmine Flower"). Composer the same way.
- **Browse.** A level picker 1–6 with the level names, plus filter chips (in the Filters popover) for each tag facet (period,
  type, origin, skill) and for length (short, medium, long). Filters within a facet are OR, across facets AND. Sort
  by level (default), title or recently practised. Each row shows the level badge, key, metre and length.
- **Search.** One box matches Chinese title, English title, composer and pinyin (whole syllables, or the initials:
  "mlh" finds 茉莉花), ignoring case, spaces and accents.
- **Imported and private pieces.** MusicXML import asks for both titles, composer, level and tags,
  prefilled from the file; they then appear in the library like built-in pieces, under "未分级" / "Unrated" (in the app
  language) when no level
  is set. Pieces from the private `lingshf/scores` repo appear only when it is available and never ship in public
  builds.
- **Attribution.** Each piece's `attribution` line shows on its detail screen and on the About screen.

## Note reading drill

Backlog P3. A one-minute set of single notes and chords to read and play; it never touches a piece's history or stars.

- **Entry.** A **Note reading** card on Home shows the last set ("92 % · 1.4 s · Bass") and **Start a set**. It is not a
  top-level destination.
- **Screen.** Like the practice screen, full screen: top bar with back, "Note reading", the level name and the piano
  status dot; one staff in the middle, a single clef with one whole note or chord and no time signature, engraved by
  Verovio and large; underneath, a quiet line "12 · 92 %" and a thin bar for the time left; the keyboard toggle.
- **Levels.** Each level adds to the notes of the levels before it:
  1. *Treble*: naturals C4–G5, treble clef.
  2. *Bass*: naturals F2–C4, bass clef (C4 is shown on either clef).
  3. *Ledger lines*: naturals A5–C6 (treble) and C2–E2 (bass).
  4. *Accidentals*: any of those notes a semitone up with a sharp or down with a flat, when that is a black key.
  5. *Chords*: two- or three-note chords on one clef from the naturals of levels 1–3, spanning at most an octave.
  Key signatures come later.
- **Prompts.** Half of the prompts, on average, come from the current level's new notes, the rest from the whole range.
  A prompt is never the same as the one before. A missed prompt comes back once within the next three.
- **Adapting.** Five prompts in a row right at the first try raise the level (up to 5). Two misses among the last four
  prompts lower it (down to 1). Either change starts the count again. A set starts at the level the profile's last set
  ended on, else level 1.
- **Answering.** A note is right when its exact pitch (octave included) is played. The first key pressed answers a single
  note. A chord is right when all its notes are down together. A key that is not in the prompt is a miss: the
  prompt's notes tint the error colour for a moment, a small label names what was played ("You played E4"), and the
  prompt stays until it is played right. Each prompt counts at most one miss. A right answer tints the notes in the
  accent colour briefly and the next prompt follows. Response time runs from the prompt appearing to the right answer.
- **The set.** The minute starts with the first prompt. A prompt still open when it ends does not count. Leaving early
  keeps nothing. The summary shows prompts answered, accuracy (right at the first try / answered), median response
  time, the level reached and up to three notes missed most ("F2 · 2"), with **Again** and **Back**. There are no stars.
- **Saved per profile.** Each finished set: when, answered, right at the first try, median response time, the level at
  the start and the end, and the misses per note. History lists the sets under **Note reading**, newest first. Deleting
  a profile deletes its sets.
- **Acceptance.** Unit tests for the level contents, prompt choice, adapting, answering and the summary; an E2E with the
  fake piano that plays right and wrong answers, sees the level rise, finishes a set and finds it on Home and in
  History for that profile only.

## Keyboard geography drill

Backlog P4. A one-minute set that names keys to find on the piano, with no score at all. It works like the
note reading drill and shares its rules unless stated here; it never touches a piece's history or stars.

- **Entry.** A **Finding keys** card on Home, under Note reading, shows the last set ("95 % · 1.1 s · Naturals") and
  **Start a set**.
- **Screen.** The note reading screen with the staff replaced by the prompt in large type: "D4", "F♯3", "B♭2",
  "Two black keys · octave 3", "Every E♭". Top bar title "Finding keys". Sharps and flats are shown as ♯ and ♭. Octaves
  are numbered from middle C = C4. The on-screen keyboard never shows names and never gives the answer away.
- **Levels.** Each level adds to the prompts of the levels before it:
  1. *Middle octave*: the naturals C4–B4.
  2. *Black-key groups*: the group of two (C♯ D♯) or of three (F♯ G♯ A♯) black keys of octave 2, 3, 4 or 5, named
     "Two black keys · octave 3"; both or all three keys are played down together.
  3. *Naturals*: the naturals C2–C6.
  4. *Sharps and flats*: the black keys from C♯2 to A♯5, each named as a sharp or as a flat (C♯3 or D♭3).
  5. *Every octave*: "Every F♯" (or "Every G♭"): every key of that name from C2 to C6, in any order, one at a time
     or together; a quiet "2 of 4" counts the keys found so far.
- **Answering.** A named note is right when that exact key (octave included) is played. A key that is not in the prompt
  is a miss, named as in note reading ("You played E4", with sharps). A key of an "Every" prompt found already is
  neither right nor a miss again. Prompts, recall of missed prompts, adapting, response time and the minute follow the
  note reading drill; the minute starts once the first prompt is on screen.
- **Saved per profile.** Kept apart from note reading sets, with the same fields; misses are counted per prompt
  ("Every F♯ · 2"). History lists them under **Finding keys**. Deleting a profile deletes them.
- **Acceptance.** Unit tests for the level contents, prompt names, answering the groups and "Every" prompts, and that
  the sets are kept apart from note reading; an E2E with the fake piano that plays right and wrong answers, finishes a
  set and finds it on Home and in History for that profile only.

## Play it back

Backlog P7. An ear drill: the app plays a short phrase and the player plays it back on the piano. It works like the
note reading drill and shares its rules unless stated here; it never touches a piece's history or stars.

- **Entry.** A **Play it back** card on Home, under Finding keys, shows the last set ("8/10 · Level 3") and
  **Start a set**.
- **Screen.** The note reading screen with the staff replaced by a large status line: "Listen…" while the phrase plays,
  then "Your turn" with "Starts on E4" under it and a quiet "2 of 4" counting the notes played right so far. Buttons
  **Replay** and **Show notes**. The top bar title is "Play it back".
- **The phrase.** 2 to 5 naturals in quarter notes at 90 bpm, played through the demo output (D8): the connected piano
  when usable, else this device. The first note is always named ("Starts on E4"). Levels add range and leaps:
  1. *Two notes*: C4–G4, the second a step from the first or the same.
  2. *Three notes*: C4–G4, steps and thirds.
  3. *Three notes*: C4–C5, any interval up to a fifth.
  4. *Four notes*: C4–C5, any interval up to an octave.
  5. *Five notes*: A3–E5, any interval up to an octave.
  A phrase is never the same as the one before. A missed phrase comes back once within the next three.
- **Answering.** Graded by pitch sequence, octave included; timing, velocity and releases are not graded. Each key
  pressed must be the phrase's next note. A wrong key is a miss: its key tints the error colour for a moment, a label
  names it ("You played F4"), the count goes back to 0 and the player starts again from the first note. Keys pressed
  while the phrase plays are ignored. **Replay** plays the phrase again and starts the answer again; it is not a miss.
  **Show notes** engraves the phrase with Verovio on one treble or bass staff, no time signature, and counts as a miss;
  the notes stay shown until the phrase is played right. Each phrase counts at most one miss. When every note has been
  played in order, the notes tint the accent colour briefly and the next phrase follows. Response time runs from the
  end of the phrase to the last right note.
- **Adapting.** Three phrases in a row right at the first try raise the level (up to 5); two misses among the last
  four lower it (down to 1). A set starts at the level the profile's last set ended on, else level 1.
- **The set.** Ten phrases, not a minute. Leaving early keeps nothing. The summary shows the phrases right at the first
  try ("8/10"), replays used, median response time and the level at the start and end, with **Again** and **Back**.
  There are no stars.
- **Saved per profile.** Kept apart from the other drills: when, right at the first try, replays, median response
  time, the level at the start and end. History lists the sets under **Play it back**. Deleting a profile deletes them.
- **Acceptance.** Unit tests for the level contents, phrase choice, answering (wrong key restarts, keys during
  playback ignored, replay and show notes), adapting and the summary; an E2E with the fake piano that hears the phrase
  on the demo output, plays right and wrong answers, finishes a set and finds it on Home and in History for that
  profile only.

## Intervals and chords

Backlog P15, part 1. An ear drill: the app plays an interval or a triad and the player answers by playing it on the
piano. It works like Play it back and shares its rules unless stated here; it never touches a piece's history or
stars. Naming answers, functional degrees in a key, other triads, inversions and seventh chords are later parts.

- **Entry.** An **Intervals and chords** card on Home, under Play it back, shows the last set ("8/10 · Level 3") and
  **Start a set**.
- **Saved sets read first.** Start is off until the profile's saved sets have been read. If the read fails, the card
  shows a calm notice ("Your sets could not be read.") with **Try again**, never an enabled Start, and the screen, if
  open, shows the same notice with **Try again** and **Back**. A failed read is never treated as no sets, and the file
  is never written after one. After a successful read the set starts at the saved level.
- **Screen.** The Play it back screen: "Listen…" while the sound plays, then "Your turn" with the given note under it
  ("Starts on E4" for an interval or triad played up or down, "Lowest note C4" for one played together) and a quiet
  "1 of 2" counting the notes played right so far. **Replay** and **Show notes**. The top bar title is "Intervals and
  chords". Nothing on screen names the interval or chord while it is asked.
- **The sound.** Through the demo output (D8), as Play it back. Up and down: quarter notes at 90 bpm. Together: all
  notes struck at once and held for two beats. The given note is any key, black or white: the lowest note of an
  interval from C3 to C5, of a triad from C3 to G4.
- **Levels.** Each level adds to the prompts of the levels before it:
  1. *Up*: major 2nd, major 3rd, perfect 5th, octave, played up.
  2. *Up and down*: adds minor 3rd, perfect 4th, major 6th; every interval so far also played down.
  3. *All intervals*: adds minor 2nd, tritone, minor 6th, minor 7th, major 7th, up and down.
  4. *Together*: every interval also played together.
  5. *Triads*: major and minor triads in root position, played up, down or together.
  Half of the prompts, on average, come from the current level's new prompts, the rest from the whole level. A prompt
  (its interval or triad, direction and given note) is never the same as the one before. A missed prompt comes back
  once within the next three.
- **Answering.** Exact pitches, octave included; timing, velocity and releases are not graded. Up and down: each key
  must be the next note, as in Play it back; a wrong key is a miss and the answer starts again from the first note.
  Together: right when all the notes are down at the same time, pressed in any order; a key that is not one of them is
  a miss, and the player lifts and tries again. Keys pressed while the sound plays are ignored. **Replay** plays it
  again and starts the answer again; it is not a miss. **Show notes** engraves the notes with Verovio on one treble or
  bass staff (a chord when played together, no time signature) and counts as a miss. Each prompt counts at most one
  miss. A right answer tints the notes in the accent colour briefly and the next prompt follows. Response time runs
  from the end of the sound to the answer.
- **Adapting.** As Play it back: three right at the first try in a row raise the level (up to 5); two misses among
  the last four lower it (down to 1).
- **The set.** Ten prompts. Leaving early keeps nothing. The summary shows the prompts right at the first try
  ("8/10"), replays used, median response time, the level at the start and end, and up to three missed most, named
  only here ("Minor 6th, down · 2"), with **Again** and **Back**. There are no stars.
- **Saved per profile.** Kept apart from the other drills: when, right at the first try, replays, median response
  time, the level at the start and end, and for each interval or triad and direction heard, how often it was heard and
  how often right at the first try. History lists the sets under **Intervals and chords**, and above them the
  profile's accuracy per interval or triad over all its sets, for those heard at least three times, lowest first.
  Deleting a profile deletes them.
- **Acceptance.** Unit tests for the level contents, prompt choice, the given note's range, answering (up, down,
  together, wrong key, keys during the sound ignored, replay and show notes), adapting, the summary and per-item
  accuracy; app tests that a failed read keeps Start off, offers Try again and writes nothing; an E2E with the fake
  piano that hears the prompt on the demo output, answers right and wrong, finishes a set and finds it on Home and in
  History for that profile only.

## Rhythm practice

Backlog P6. Tempo mode with the pitches taken away: the player taps the rhythm of the selected hands on any one key,
and only the timing is graded.

- **Entry.** **Rhythm only** in the settings' **More**, next to the metronome. Turning it on selects tempo mode and turns
  off the tempo ladder, chunks and hands in turn; choosing wait mode or the ladder turns it off. Like choosing the mode,
  turning it on or off starts practice again, even mid-run, so a run is graded wholly one way. The summary chip reads
  "Rhythm · 75 % · m. 5–12".
- **Screen.** The practice screen as in tempo mode, with the score, cursor, count-in and metronome (R14). A quiet line
  under the top bar says "Tap the rhythm on any key". The on-screen keyboard works the same: any key is a tap.
- **Grading.** R6 as written, with every expected event of the selected hands (R1: one onset, a chord included)
  needing one pitch, the same for all events, and every key pressed counted as that pitch. So a tap goes to the
  earliest open event and grades it on time, early or late by its offset; an event with no tap is missed; a tap while
  no ungraded event is open is a wrong note, shown as an "extra tap", and a tap that no ungraded open event takes but
  that falls inside the window of an event already graded is ignored (when windows overlap, the next event takes it). Releases, velocity and the pedal are not graded.
- **Report.** The tempo-mode timing line (on time, early, late, missed, mean offset) and, per measure, one row of its
  beats: each event a mark at its beat, above the line when early, below when late, on it when on time, hollow when
  missed, with its offset in ms on hover or long press. Extra taps are counted per measure like wrong notes.
- **Saved.** History keeps the session with the mode "Rhythm"; it gives no stars, does not count toward the goal or
  ladder and is not recorded as a take.
- **Acceptance.** Unit tests for the mapping to R6 (any pitch taps, chords as one tap, extra and ignored taps, missed
  events) and the per-beat report; an E2E with the fake piano tapping one key early, late, on time, missing one event
  and adding an extra tap, then checking the report and the History entry.

## Record and compare

Backlog P17. Every pass the player plays is kept as a take, so they can hear themselves, compare with the demo and keep
their best. Takes never change grading, stars or history; they only add listening.

- **What is recorded.** Each pass of a practice session (wait or tempo mode, ladder, chunks and hotspot practice
  included) from the first expected event to the end of the pass: every note on and off with its velocity, and the
  sustain pedal (CC64), timed in milliseconds from the start of the pass, plus the times the cursor moved on. Demo
  playback, count-in clicks and drills are not recorded. A pass with no note played is not kept.
- **Kept per profile and piece.** The 10 most recent takes, plus any the player kept with **Keep** (★, up to 20 per
  piece). Each take shows its date, section, hands, mode, tempo, accuracy and length. Deleting a profile deletes its
  takes; **Delete** removes one take.
- **Report.** Under the result, a quiet row: **Play my take** (the last pass), **Compare** and ★ **Keep**.
- **Piece detail.** A **Takes** list, newest first, kept takes marked ★, each with **Play**, **Compare**, **Keep**,
  **Export** and **Delete**. Empty state: "Your passes will appear here."
- **Playback.** Through the demo output (D8): the connected piano over MIDI out when usable, else the device sound. The
  score cursor follows the recorded cursor times. In wait mode a gap of more than 3 s with no key down plays as 1 s;
  tempo-mode takes play exactly as recorded. **Stop** ends playback; keys played meanwhile are not graded.
- **Compare.** Plays the take, a short pause, then the demo of the same section and hands at the take's tempo; a quiet
  label shows which one is playing ("Your take" / "Demo").
- **Export.** A Standard MIDI File (format 0, 1000 ticks per quarter at 60 bpm, so one tick is one millisecond), the
  take as recorded without shortened gaps, named "<piece> <yyyy-mm-dd hh.mm>.mid", offered through the platform share
  or save sheet.
- **Acceptance.** Unit tests for capturing a pass (notes, velocities, pedal, cursor times, pass boundaries), keeping
  the 10 latest plus kept takes, the wait-mode gap rule and the MIDI file bytes; an E2E with the fake piano that plays
  a pass, plays the take back from the report to the output, keeps it, finds it under Takes and exports it.

## Scales

Backlog P11, first part: major and harmonic minor scales in every key with standard fingering, practised through the
tempo ladder. Arpeggios and chords follow as a later part with their own fingering table. Each scale is a generated
score practised exactly like a piece (R6, R9, R11, R14 unchanged); only what is listed here is new.

- **Entry.** A **Scales** card on Home, under Play it back, shows the last scale practised ("D major · reached 68 %")
  and **Choose a scale**. It opens the Scales screen (top bar title "Scales"): an **Octaves** choice (1 or 2, default
  1) and a grid of the 24 keys in two rows in circle-of-fifths order, majors C G D A E B F♯ D♭ A♭ E♭ B♭ F, minors
  a e b f♯ c♯ g♯ e♭ b♭ f c g d. Tapping a key opens that scale's piece detail (settings card, **Start**, **Listen**).
  Keys are 48 dp touch targets and the columns keep that size; where the 12 columns do not fit (phones), the grid
  scrolls horizontally rather than shrinking.
- **Progress.** Each key in the grid, for the chosen octaves, shows nothing when never practised, a ring when
  practised, and a filled dot once a tempo ladder (R11) on it was completed on the whole scale (every measure, not a
  section) with both hands together at a target of 100 % or more.
- **The score.** Grand staff, the key's signature (sharps for G D A E B F♯ and e b f♯ c♯ g♯; flats for F B♭ E♭ A♭ D♭
  and d g c f b♭ e♭), 4/4, quarter = 60, title "D major scale" or "F♯ minor scale (harmonic)" with "· 2 octaves" when
  two. The right hand starts on the tonic from C4 to B4 on the treble staff, the left hand one octave lower on the
  bass staff, in parallel motion. Each hand goes up the given octaves and back down in eighth notes; the last note
  lasts to the end of its measure (1 octave: 2 measures, 2 octaves: 4). Harmonic minor raises the 7th by an
  accidental (G♯ in a minor, F𝄪 in g♯ minor, D♮ in e♭ minor). Every note shows its finger, above for the right hand,
  below for the left.
- **Fingering.** From the table below. Going up, each hand uses its fingers for scale degrees 1–7 in turn, except the
  right hand's top tonic and the left hand's bottom tonic, which use the extra finger; coming down uses the same
  finger on each note as going up.

  | Keys | Right hand, degrees 1–7 · top | Left hand, bottom · degrees 1–7 |
  | --- | --- | --- |
  | C G D A E, a e d g c | 1231234 · 5 | 5 · 1432132 |
  | F, f | 1234123 · 4 | 5 · 1432132 |
  | B, b | 1231234 · 5 | 4 · 1321432 |
  | F♯ | 2341231 · 2 | 4 · 4321321 |
  | D♭ | 2312341 · 2 | 3 · 3214321 |
  | A♭, E♭, B♭ (major) | A♭ 3412312, E♭ 3123412, B♭ 4123123; top as degree 1 | 3 · 3214321 |
  | f♯ | 3412312 · 3 | 4 · 4321321 |
  | c♯, g♯ | 3412312 · 3 | 3 · 3214321 |
  | e♭ | 3123412 · 3 | 2 · 2143213 |
  | b♭ | 4123123 · 4 | 2 · 2132143 |

  Fingering is shown, not graded: MIDI cannot tell fingers apart.
- **Practice.** A scale never practised starts in tempo mode with the tempo ladder on, both hands and the whole
  score; after that the profile's last settings for it apply, as for any piece. Everything else (hands, tempo, wait
  mode, metronome, Listen) works as for a piece.
- **Evenness.** The report of a tempo-mode session on a scale adds "Evenness ±18 ms": the population standard
  deviation of the R6 offsets (ms) of all events graded on time, early or late in its finished passes together,
  rounded half up to whole ms; it is not shown with fewer than two such events. History keeps it with the session.
  This is the onset-evenness subset of P18; the rest of P18 (inter-onset analysis, graphs, hand synchronisation) is
  not part of Scales.
- **Saved.** Sessions are saved per profile like a piece's, under the scale's title, with stars (R9) and ladder
  records (R11); they show in History, not in the Library, and Home's Continue and recent pieces list only library
  pieces.
- **Acceptance.** Unit tests generating all 24 keys for 1 and 2 octaves: pitches and spelling, rhythm and measures,
  the fingering of every note for both hands, the key signatures; evenness (none, one and several events, rounding);
  the grid marks. An E2E with the fake piano: open Scales, pick D major, play two clean passes so the ladder moves up,
  stop, and find the evenness in the report, the session in History and a ring on D in the grid. A stopped ladder run
  shows no report, so the History entry plus a separate plain-tempo report satisfies the evenness acceptance.

## Performance

Backlog P20. The player plays the whole piece once, as on stage: no pause, no retries, at the target tempo, recorded
and scored. Grading is R6 tempo mode with stars by R9; only what is listed here is new.

- **Entry.** **Perform** on a library piece's detail screen, next to **Start** and **Listen** (not on scales). It opens
  the performance screen in its ready state: the score at its first page, one quiet line "Whole piece · both hands ·
  90 % (♩ = 108)" and **Begin**. Back leaves without anything saved. Perform, like Start and Listen, is off while the
  profile's history or settings of the piece could not be read: the detail screen shows the calm notice "Your practice
  history or settings for this piece could not be read." with **Try again** and **Back** instead. Begin stays off until
  both have been read (the settings hold its target tempo); if either read fails, the line says "Your settings for this
  piece could not be read." with **Try again** and **Back**, and it is never taken for no settings. The performance
  setup (whole piece, both hands, target tempo, no ladder or metronome) is fixed once read: settings read later never
  change it or a performance under way, and it is never saved as the piece's settings.
- **What is played.** Every measure in performance order (R8.10), both hands, tempo mode (R6) at the piece's target
  tempo: the ladder's target when the tempo ladder is on, else its tempo percent (100 % for a piece never practised).
  Chunks, hands in turn, rhythm only and the section are not used, and the piece's settings are not changed. The
  count-in is played as set for the piece (R14); the metronome does not click after it.
- **Screen.** Distraction-free: the score fills the screen and follows the cursor (D10); the top bar shows only the
  title, the piano status dot and **End**. There is no transport, settings chip, demo or tempo control, and no grade,
  wrong-note or timing marks while playing. The on-screen keyboard shows only when no piano is connected. On phones
  the screen is full screen like practice.
- **No pause.** Nothing pauses a performance. **End** asks "End the performance? It will not be saved." with **End**
  and **Keep playing** (playing goes on while it shows). Ending, going back, the app going to the background or the
  piano disconnecting stops the performance; an unfinished performance is discarded (no History entry, no take) and,
  unless the player ended it, a banner says "The performance stopped. Nothing was saved."
- **Report.** When every event is graded (R6.7) the report opens with the title "Performance": stars (R9, tempo),
  accuracy, the timing line, **Most mistakes**, and the takes row (**Play my take**, **Compare**, ★ **Keep**).
  Buttons: **Perform again**, **Practise these measures** (only when there are mistakes) and **Back**.
- **Saved.** A History entry marked "Performance", with its tempo, stars, timing and measure mistakes. It counts
  toward best stars, Most mistakes (R10), practice time and the daily goal, and is never a ladder record. Nothing is
  saved when the profile's history could not be read: no performance begins then (see Entry), and the file is not
  overwritten.
- **Take.** The performance is recorded as one take (P17, the whole piece from the first event) labelled
  "Performance" in Takes, and kept automatically (★) when the piece has fewer than 20 kept takes, else saved like any
  recent take. The History entry shows **Play** for its take while that take exists.
- **Acceptance.** Unit tests for the performance settings (target tempo from the ladder or the tempo, whole piece,
  both hands), the History entry (Performance mark, stars, timing, take id, never a ladder record) and the take kept
  automatically or not when 20 are kept. An E2E with the fake piano: Perform, Begin, play the piece with one wrong
  note, see the report with its stars and timing, find the Performance entry in History and its ★ take under Takes;
  then a second performance ended with **End** leaves no entry and no take.

## Sight-reading

Backlog P12, first part: short generated excerpts, each seen for the first time and played once in tempo mode. Grading
is R6 tempo mode with stars by R9 (R14 for the count-in); only what is listed here is new. Excerpts taken from easier
library pieces are a later part.

- **Entry.** A **Sight-reading** card on Home, under Intervals and chords, shows the last excerpt ("★★ · Level 2") and
  **Start**. It opens the sight-reading screen in its ready state.
- **Saved excerpts read first.** Start is off until the profile's saved excerpts have been read. If the read fails, the
  card shows a calm notice ("Your sight-reading could not be read.") with **Try again**, never an enabled Start, and the
  screen, if open, shows the same notice with **Try again** and **Back**. A failed read is never treated as none saved,
  and the file is never written after one. After a successful read the excerpt is made at the saved level (1 for a
  profile with none).
- **Ready.** The top bar title is "Sight-reading". The new excerpt is engraved with Verovio and shown whole, with one
  quiet line "Level 2 · ♩ = 66 · look it over, then Begin", a **Metronome** switch (on by default, remembered per
  profile) and **Begin**. Nothing is played before Begin: no Listen, no demo, no hands or tempo choice.
- **Playing.** Begin plays the one-bar count-in (R14) and the player plays the excerpt once, both written hands, in
  tempo mode (R6) at its tempo; the metronome clicks through it when on. The score stays in view with the cursor (D10);
  no grade, wrong-note or timing marks show while playing. There is no pause or retry. **End** stops at once and saves
  nothing; so do going back, the app going to the background and the piano disconnecting, with the banner "The excerpt
  stopped. Nothing was saved." unless the player ended it. The on-screen keyboard shows only when no piano is
  connected; the screen is full screen on phones like practice.
- **Report.** When every event is graded (R6.7): the title "Sight-reading · Level 2", stars (R9, tempo), accuracy and
  the timing line, then the excerpt again with its wrong and missed notes marked. Buttons **Next excerpt** (a new
  excerpt at the level now reached, in its ready state), **Listen** (the excerpt played through the demo output, D8,
  with the cursor; it is never a pass) and **Back**.
- **Levels.** Each excerpt is generated from the level's rules; every level keeps the ones before it unless stated.
  1. Right hand alone, treble staff, C major, 4/4, 4 measures, whole, half and quarter notes, steps only within
     C4–G4, starting and ending on C; ♩ = 60.
  2. Left hand alone, bass staff, the same rules within C3–G3; ♩ = 60.
  3. One hand at a time (right or left, chosen at random), keys C, G and F major, 3/4 as well as 4/4, skips of a
     third, dotted halves; still a five-finger position on the tonic; ♩ = 66.
  4. Both hands on a grand staff: the right hand as level 3, the left hand whole or half notes (dotted half in 3/4) on
     the tonic or the dominant below, ending on the tonic; ♩ = 66.
  5. Both hands, adds D and B♭ major and A minor (natural), pairs of eighths and dotted quarter then eighth in the
     right hand, skips up to a fifth; ♩ = 72.
  6. Both hands, 8 measures, adds A and E♭ major and E and D minor (harmonic minor's raised 7th by an accidental),
     the left hand also in quarter notes; the right hand plays measures 5–6 in the five-finger position on the
     dominant and returns to the tonic's for measures 7–8; ♩ = 80.
  Every excerpt ends on the tonic on the first beat of its last measure, held to the end. The right hand's five-finger
  position starts on the tonic from C4 to B4, the left hand's one octave lower.
- **Unseen.** An excerpt is identified by its notes (each hand's pitches and durations in order, the key and the
  meter). A new excerpt is generated again until it matches none of the profile's last 50 saved excerpts and not the
  one just shown. When none is left at the level, no seen excerpt is shown as new: the app says "You've read every
  excerpt at this level." and offers **Start over** and **Change level**. Start over makes the excerpts saved at that
  level so far unseen again (they stay in History and still count for adapting) and draws one. Change level shows
  Levels 1–6; the level chosen becomes the profile's level, is saved with its sight-reading, resets the run, and
  adapting continues from there.
- **Adapting.** Two excerpts in a row with 3 stars raise the level (up to 6); two in a row with 0 or 1 star lower it
  (down to 1). A level change resets the run. Ended excerpts do not count.
- **Saved per profile.** Kept apart from pieces and the other drills: when, the level, the excerpt's identity, the
  R6.8 counts (total, first try, wrong, missed), stars and the mean timing offset. History lists them under
  **Sight-reading** (newest first: date, level, stars, accuracy). They do not count toward best stars, Most mistakes,
  practice time or the daily goal, and they are not takes. Deleting a profile deletes them.
- **Acceptance.** Unit tests for each level's generator over many seeds (key, meter, measures, durations filling each
  measure, ranges, steps and skips, the ending), the unseen check against the last 50, adapting (up, down, reset,
  limits) and the saved record. App tests that a failed read keeps Start off, offers Try again and writes nothing, and
  that a late read for another profile changes nothing. An E2E with the fake piano: Start, Begin, play the excerpt with
  one wrong note, see the report with its stars and the wrong note marked, Next excerpt gives a different excerpt, the
  excerpt is in History for that profile only; an excerpt ended with End saves nothing.

## Visual style

- One palette and type scale for every platform, in light and dark themes, following the Principle.
- **Tokens** (platforms map them to their own theme APIs):

  | Token | Light | Dark | Use |
  | --- | --- | --- | --- |
  | accent | #2F5BD3 | #7C9CF5 | Primary button, selection, section, current measure tint |
  | bg / surface / surface-2 | #F6F7F9 / #FFFFFF / #F0F2F5 | #111317 / #1A1D23 / #22262E | Page / cards, bars / segmented controls, tags, popover rows |
  | line | #E1E4EA | #2E333C | Borders, staff lines on cards |
  | text / secondary / faint | #16181D / #5B6270 / #666D7A | #ECEEF2 / #A6ADBA / #8E95A1 | Text levels; faint ≥ 4.6:1 on every surface (bg, surface, surface-2) |
  | ok / err / timing | #24773A / #C92A2A / #9C5A14 | #5CC07A / #F07171 / #F0A85C | Correct, wrong, early or late; ≥ 3:1 on the score paper as note colours, ≥ 4.5:1 as state text (high contrast: the system highlight, told apart by the words) |
  | score paper / ink | #FFFFFF / #16181D | #16181D / #D9DCE3 | The score's surface and its notes |
  | star | #E3A008 | #E3A008 | Stars only |

- Radii 6 (chips), 10 (buttons, inputs), 14 (cards); spacing on a 4-point grid; one shadow level for cards and one for
  popovers. Type: the platform UI font (Segoe UI Variable / Microsoft YaHei UI, SF Pro / PingFang SC, Roboto / Noto Sans
  SC); sizes 12, 14 (body), 16, 20, 28 (headline); numbers in tiles 28 semibold.
- The score is always on a plain surface (white in light, near-black in dark with light notes); no paper textures.
- Empty, loading and error states each have one short sentence that says what to do next.
- Built-in pieces from PDMX show their attribution line (`fixtures/complex/SOURCES.md`) on the detail and About
  screens.

## Acceptance

- **Unit tests:** create, rename and delete profiles; data isolated between profiles; the `fixtures/stars/stars.json`
  cases (R9).
- **E2E with the fake piano:** launch → continue the last piece in ≤ 2 taps; pick a piece, change hands and tempo on
  the piece page, practise, change tempo from the toolbar (practice keeps going, the change applies at the next pass,
  the next note is still graded), change the goal in **More** in a plain wait session (practice pauses, the goal
  changes at once, the pass keeps its place) and again with chunks on (it waits for the next start, the chunk keeps its
  goal and place, as `FakePianoE2E.ps1` M0 #163 R1), finish, see the report and its stars; switch profile and see none of the first profile's history.
- **Stability E2E:** open every built-in piece in turn and practise one pass of each with the fake piano, no crash or
  hang; unplug the fake piano mid-pass (practice pauses, position kept, **用屏幕键盘继续** resumes); open a malformed
  file (error with **重试**, library still usable). Budgets from Stability and performance are measured and reported
  as median and spread; missing data is reported as invalid, never as 0 ms.
- **Layout checks:** exactly the 8 toolbar controls and a top bar with only back and the piano pill (see Practice
  screen, What counts); with a piano connected the score covers ≥ 75 % of a
  1280×800 window (Windows, iPad landscape) and of an Android phone in landscape. Without a piano, with the on-screen
  keyboard shown, it covers ≥ 60 %, and hiding the keyboard (one click) restores ≥ 75 %.
- **Screenshots in CI:** Home, Library, Piece page, Practice, Report, History and Settings on every platform, light and
  dark, for review and QA, compared side by side with the mockups in `design/redesign-2026-12/`.
- **Language check:** no screen shows a two-language label outside piece titles and composers; level names and
  "未分级" / "Unrated" follow the app language.
- **Contrast check:** every text token, including faint, is ≥ 4.5:1 on bg, surface and surface-2 in both themes.
