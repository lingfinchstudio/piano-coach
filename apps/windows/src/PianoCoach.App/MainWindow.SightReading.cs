using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Input;
using PianoCoach.Playback;
using PianoCoach.Practice;
using PianoCoach.Score;
using Windows.UI;

namespace PianoCoach.App;

/// <summary>
/// Sight-reading (docs/ux.md "Sight-reading", backlog P12 part 1): a generated excerpt (<see cref="SightReading"/>), seen
/// for the first time and played once in tempo mode. It runs on the practice screen as a performance does
/// (<see cref="PerformState.Sight"/>): the excerpt's score takes the piece's place until the screen is left. Finished
/// excerpts are saved per profile in their own file (<see cref="SightStore"/>), never as History entries or takes.
/// </summary>
public sealed partial class MainWindow
{
    private const string SightStopped = "The excerpt stopped. Nothing was saved.";

    private static readonly Color SightWrongColor = Color.FromArgb(255, 0xC4, 0x2B, 0x1C);
    private static readonly Color SightMissedColor = Color.FromArgb(255, 0xE0, 0x6C, 0x00);

    private readonly Dictionary<string, SightStore> _sightStores = [];
    private readonly SightReads _sightReads = new();

    // The next excerpt, made once the saved ones are read (and after each report), so Start shows it at once and the
    // fake piano that sight-reads knows it before Start.
    private SightExcerpt? _sightNext;
    private int _sightDraws; // excerpt draws started, for PIANOCOACH_SIGHT_FAIL_DRAW
    private Random? _sightRandom;

    // The piece's score while an excerpt is shown in its place; it comes back when the sight-reading screen is left.
    private KeptScore? _sightKept;
    private int _sightDraw;
    private bool _syncingSightMetronome;

    private sealed record KeptScore(ScoreDocument? Previous);

    private Random SightRandom => _sightRandom ??= DrillSeed is { } seed ? new Random(seed) : new Random();

    private void InitSight()
    {
        _input.FakeSightScript = FakeSightScript;
        RefreshSight();
    }

    private SightStore SightStoreOf(Profile p)
    {
        if (!_sightStores.TryGetValue(p.Id, out var store))
        {
            store = new SightStore(_profiles.SightReadingPath(p));
            _sightStores[p.Id] = store;
        }

        return store;
    }

    /// <summary>The saved excerpts and those still being saved, for the active profile.</summary>
    private IReadOnlyList<SightRecord> SightSaved =>
        _profile is { } p ? _pendingSaves.WithUnsaved(SightStoreOf(p), _sightReads.Data.Records) : _sightReads.Data.Records;

    /// <summary>A profile was chosen: its sight-reading is read anew; Start waits for it.</summary>
    private async Task LoadSightAsync(Profile p)
    {
        _sightNext = null;
        var token = _sightReads.Begin(p.Id);
        RefreshSight();
        try
        {
            var state = await SightStoreOf(p).LoadAsync();
            if (_closed || !_sightReads.Succeeded(token, _profile?.Id, state.Data))
            {
                _log.Info("Sight-reading read dropped: no longer current");
                return;
            }

            if (state.SetAsideAs is { } aside)
            {
                Show(InfoBarSeverity.Warning, "Your sight-reading could not be read", $"It was kept as {aside} in {HistoryDir}.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            if (_closed || !_sightReads.Fail(token, _profile?.Id))
            {
                return;
            }

            _log.Info($"Sight-reading could not be read: {ex.Message}");
            ShowReadFailed("Your sight-reading could not be read", ex.Message, () => RetrySightRead(p), "Your excerpts are kept; try again in a moment.");
            if (_perf is { Sight: not null, Stage: not PerformStage.Running } open)
            {
                open.Stage = PerformStage.ReadFailed; // the screen shows the notice with Try again and Back
            }

            RefreshSight();
            RefreshPerformance();
            return;
        }

        MakeNextExcerpt();
        if (_perf is { Sight: not null, Stage: PerformStage.ReadFailed } again)
        {
            again.Stage = PerformStage.Ready;
        }

        RefreshSight();
        RefreshPerformance();
    }

    private void OnSightRetry(object sender, RoutedEventArgs e)
    {
        if (_profile is { } p)
        {
            RetrySightRead(p);
        }
    }

    private void RetrySightRead(Profile p)
    {
        if (_sightReads.Reading || !_sightReads.Failed || _profile?.Id != p.Id)
        {
            return;
        }

        _log.Info("Sight-reading is read again");
        _ = LoadSightAsync(p);
    }

    /// <summary>The excerpt Start (or Next excerpt) shows: at the level reached, unseen among the saved ones and the one shown.</summary>
    private void MakeNextExcerpt(string? shown = null)
    {
        var records = SightSaved;
        var level = SightLevelNow(records);
        _sightNext = SightPool is { } pool
            ? SightLevels.NewExcerpt(level, records, shown, new Random(DrillSeed ?? 1), tries: pool, resetAt: _sightReads.Data.ResetAt(level))
            : SightLevels.NewExcerpt(level, records, shown, SightRandom, resetAt: _sightReads.Data.ResetAt(level));
    }

    /// <summary>The level reached: from the level last chosen in Change level, if any, adapting from there.</summary>
    private int SightLevelNow(IReadOnlyList<SightRecord> records) => SightLevels.Of(records, _sightReads.Data.Chosen).Level;

    private void RefreshSight()
    {
        var records = SightSaved;
        var card = _sightReads.Card(records);
        SightHome.Text = card.Text;
        SightStart.IsEnabled = card.StartEnabled && _loader is not null;
        SightRetry.Visibility = Shown(card.RetryShown);
        SightRetry.IsEnabled = card.RetryEnabled;
        SightRecords.Text = records.Count == 0 ? "No excerpts yet."
            : string.Join("\n", records.OrderByDescending(r => r.FinishedAt).Take(20).Select(SightLevels.Line));
    }

    // ---- The screen ----

    private void OnSightStart(object sender, RoutedEventArgs e)
    {
        if (!_sightReads.CanSave || _screen != Screen.Home)
        {
            return;
        }

        _ = ShowExcerptAsync(null);
    }

    /// <summary>Draws a new excerpt and shows it in its ready state: from Home (<paramref name="perf"/> null) or Next excerpt.</summary>
    private async Task ShowExcerptAsync(PerformState? perf)
    {
        if (_loader is not { } loader || _profile is not { } p || !_sightReads.CanSave)
        {
            return;
        }

        var shown = perf?.Sight?.Identity;
        if (_sightNext is not { } excerpt || excerpt.Identity == shown || excerpt.Level != SightLevelNow(SightSaved))
        {
            MakeNextExcerpt(shown);
            if (_sightNext is not { } fresh)
            {
                // Exhausted: never a seen excerpt as new. Nothing changes until Start over or Change level.
                _log.Info("Sight-reading has no unseen excerpt left at this level");
                ShowSightExhausted(perf, p);
                RefreshSight();
                return;
            }

            excerpt = fresh;
        }

        var draw = ++_sightDraw;
        var before = perf?.Stage;
        SightStart.IsEnabled = false;
        if (perf is not null)
        {
            perf.Stage = PerformStage.Reading;
            RefreshPerformance();
        }

        ScoreDocument doc;
        try
        {
            if (FailSightDraw(++_sightDraws))
            {
                throw new InvalidOperationException("Test mode: this excerpt draw fails (PIANOCOACH_SIGHT_FAIL_DRAW).");
            }

            doc = await loader.LoadAsync(SightReading.MusicXml(excerpt), Score.WantedPageWidth);
        }
        catch (Exception ex) when (ex is FormatException or ObjectDisposedException or InvalidOperationException)
        {
            _log.Info($"Sight-reading excerpt could not be drawn: {ex.Message}");
            Show(InfoBarSeverity.Warning, "The excerpt cannot be drawn", ex.Message);
            RestoreAfterDraw(perf, before, draw);
            return;
        }

        var current = draw == _sightDraw && !_closed && _profile?.Id == p.Id
            && (perf is null ? _screen == Screen.Home : ReferenceEquals(_perf, perf) && _screen == Screen.Practice);
        if (!current)
        {
            _log.Info("Sight-reading excerpt dropped: no longer current");
            RestoreAfterDraw(perf, before, draw);
            return;
        }

        _sightNext = null;
        if (perf is null)
        {
            if (_demo.Active)
            {
                _demoStoppedBy = "Sight-reading";
                _demo.Stop();
            }

            _perfGate.Invalidate();
            EndPractice();
            perf = new PerformState();
            _perf = perf;
        }

        perf.Sight = excerpt;
        EndPractice();
        _sightKept ??= new KeptScore(_score);
        _score = doc;
        ScoreAttribution.Visibility = Visibility.Collapsed; // the piece's credit is not the excerpt's
        Score.SetPages(doc.Pages, width => loader.RenderAsync(doc.MusicXml, width, doc.Timeline.MeasureIds));
        _log.Info($"Sight-reading ready: level {excerpt.Level}, {excerpt.Key.Name}, {excerpt.Beats}/4, {excerpt.Measures} measures, ♩ = {excerpt.TempoBpm}; "
            + $"excerpt {excerpt.Identity}");
        ShowScreen(Screen.Practice);
        SetUpSight(perf);
        RefreshSight();
    }

    /// <summary>
    /// A draw that showed nothing: a Next excerpt from <paramref name="perf"/> returns to the stage it left (the report or
    /// the ready excerpt, with their buttons) unless a later draw, End or Back has taken over since.
    /// </summary>
    private void RestoreAfterDraw(PerformState? perf, PerformStage? before, int draw)
    {
        if (perf is not null && before is { } stage && draw == _sightDraw && ReferenceEquals(_perf, perf) && perf.Stage == PerformStage.Reading)
        {
            perf.Stage = stage;
            RefreshPerformance();
        }

        RefreshSight();
    }
    /// <summary>
    /// In test mode PIANOCOACH_SIGHT_POOL=n shrinks each level to the first n excerpts of the drill seed, so an E2E can run
    /// out of unseen excerpts.
    /// </summary>
    private static int? SightPool =>
        MidiInputService.FakePianoEnabled
        && int.TryParse(Environment.GetEnvironmentVariable("PIANOCOACH_SIGHT_POOL"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
        && n > 0 ? n : null;

    /// <summary>In test mode PIANOCOACH_SIGHT_FAIL_DRAW=n fails the n-th excerpt draw (E2E: Next excerpt that cannot be drawn).</summary>
    private static bool FailSightDraw(int draw) =>
        MidiInputService.FakePianoEnabled
        && int.TryParse(Environment.GetEnvironmentVariable("PIANOCOACH_SIGHT_FAIL_DRAW"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
        && n == draw;

    /// <summary>The ready state: the excerpt's tempo run (both written hands, 100 %, its count-in) waiting for Begin.</summary>
    private void SetUpSight(PerformState perf)
    {
        EndPractice();
        _rhythmRun = false;
        perf.TempoPercent = 100;
        perf.Stage = PerformStage.Ready;
        perf.TakeId = null;
        perf.Played = false;
        var excerpt = perf.Sight!;
        var events = new List<PracticeEvent>();
        foreach (var ev in _score!.Timeline.ExpectedEvents(Hands.Both))
        {
            var pe = ToPractice(ev);
            _drawn[pe] = ev;
            _takeIndex[pe] = events.Count;
            events.Add(pe);
        }

        ReadClickTrack();
        try
        {
            _tempo = new TempoSession(events, null, excerpt.TempoBpm, 100, CountInBeats(events), [new TempoPoint(0, excerpt.TempoBpm)]);
        }
        catch (ArgumentException ex)
        {
            Show(InfoBarSeverity.Warning, NothingToPractice, ex.Message);
        }

        _historySaved = false;
        _setup = null; // not a piece's practice: no History entry and no take
        _syncingSightMetronome = true;
        SightMetronome.IsOn = _sightReads.Data.Metronome;
        _syncingSightMetronome = false;
        Score.ResumeFollow(jump: false);
        ResetPracticeView();
    }

    /// <summary>The piece's score comes back in the excerpt's place (the screen was left, or the practice set up again).</summary>
    private void RestorePieceScore()
    {
        if (_sightKept is not { } kept)
        {
            return;
        }

        _sightKept = null;
        _score = kept.Previous;
        ScoreAttribution.Visibility = Shown(kept.Previous is not null && ScoreAttribution.Text.Length > 0);
        var loader = _loader;
        Score.SetPages(kept.Previous?.Pages ?? [],
            kept.Previous is { } previous && loader is not null ? width => loader.RenderAsync(previous.MusicXml, width, previous.Timeline.MeasureIds) : null);
        RefreshSight();
    }

    private async void OnSightMetronome(object sender, RoutedEventArgs e)
    {
        if (_syncingSightMetronome || _profile is not { } p || !_sightReads.CanSave || _sightReads.Data.Metronome == SightMetronome.IsOn)
        {
            return;
        }

        var on = SightMetronome.IsOn;
        try
        {
            var state = await SightStoreOf(p).SetMetronomeAsync(on);
            if (_profile?.Id == p.Id && _sightReads.CanSave)
            {
                _sightReads.Saved(state.Data);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Show(InfoBarSeverity.Warning, "The metronome setting was not saved", ex.Message);
        }
    }

    /// <summary>
    /// No unseen excerpt is left at the level (docs/ux.md "Sight-reading"): Start over makes that level's saved excerpts
    /// unseen again; Change level shows Levels 1–6 and the one chosen becomes the profile's level.
    /// </summary>
    private void ShowSightExhausted(PerformState? perf, Profile p)
    {
        Show(InfoBarSeverity.Informational, "你已读完这一级的所有片段 · You've read every excerpt at this level.", "");
        var over = new Button { Content = "重新开始 · Start over" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(over, "SightStartOver");
        over.Click += (_, _) => _ = SightStartOverAsync(perf, p);
        var change = new Button { Content = "换一级 · Change level" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(change, "SightChangeLevel");
        var levels = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Visibility = Visibility.Collapsed };
        for (var n = 1; n <= 6; n++)
        {
            var level = n;
            var pick = new Button { Content = string.Create(CultureInfo.InvariantCulture, $"第 {level} 级 · Level {level}") };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(pick, string.Create(CultureInfo.InvariantCulture, $"SightLevel-{level}"));
            pick.Click += (_, _) => _ = SightChooseLevelAsync(perf, p, level);
            levels.Children.Add(pick);
        }

        change.Click += (_, _) => levels.Visibility = Visibility.Visible;
        Notice.ActionButton = over;
        Notice.Content = new StackPanel { Spacing = 4, Children = { change, levels } };
    }

    private Task SightStartOverAsync(PerformState? perf, Profile p) =>
        SightExhaustedChoiceAsync(perf, p, store => store.StartOverAsync(SightLevelNow(SightSaved), DateTimeOffset.Now), "Start over was not saved");

    private Task SightChooseLevelAsync(PerformState? perf, Profile p, int level) =>
        SightExhaustedChoiceAsync(perf, p, store => store.ChooseLevelAsync(level, DateTimeOffset.Now), "The level was not saved");

    /// <summary>Saves Start over or Change level for <paramref name="p"/>, then draws the next excerpt if still current.</summary>
    private async Task SightExhaustedChoiceAsync(PerformState? perf, Profile p, Func<SightStore, Task<SightState>> save, string failed)
    {
        if (_profile?.Id != p.Id || !_sightReads.CanSave)
        {
            return;
        }

        Notice.IsOpen = false;
        try
        {
            var state = await save(SightStoreOf(p));
            if (_profile?.Id != p.Id || !_sightReads.CanSave)
            {
                return;
            }

            _sightReads.Saved(state.Data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Show(InfoBarSeverity.Warning, failed, ex.Message);
            return;
        }

        _sightNext = null;
        RefreshSight();
        var current = perf is null ? _screen == Screen.Home : ReferenceEquals(_perf, perf) && _screen == Screen.Practice;
        if (current)
        {
            await ShowExcerptAsync(perf);
        }
    }

    /// <summary>Clicks through a tempo run: ordinary practice as its setting says, a sight-reading excerpt as its switch says, a performance never.</summary>
    private bool TempoClicksOn => _perf is null ? MetronomeOn : _perf.Sight is not null && SightMetronome.IsOn;

    // ---- Finished ----

    /// <summary>Every event was graded: the report shows, the excerpt is saved and the next one is made.</summary>
    private void SightFinished(SightExcerpt excerpt)
    {
        if (_tempo is not { } tempo)
        {
            return;
        }

        var report = tempo.Report(_played.Watermark);
        var stars = Stars.For(PracticeMode.Tempo, report.TotalEvents, report.CompletedEvents, report.FirstTryEvents, 1, finished: true);
        var record = new SightRecord(DateTimeOffset.Now, excerpt.Level, excerpt.Identity, report.TotalEvents, report.FirstTryEvents, report.WrongNoteCount,
            report.Timing.Missed, stars, report.CompletedEvents > 0 ? (int)Math.Round(report.Timing.MeanOffsetMs) : null);
        ReportStars.Text = Stars.Text(stars);
        ReportStars.Visibility = Visibility.Visible;
        _log.Info($"Sight-reading finished: level {excerpt.Level}, {stars} stars, {report.FirstTryEvents}/{report.TotalEvents} first try, "
            + $"{report.WrongNoteCount} wrong, {report.Timing.Missed} missed");
        if (_profile is { } p && _sightReads.CanSave && SightFile.IsValid(record))
        {
            var save = _pendingSaves.Add(new PendingSightSave(SightStoreOf(p), record));
            _ = SaveSightAsync(p, save);
        }

        MakeNextExcerpt(excerpt.Identity);
        RefreshSight();
    }

    private async Task SaveSightAsync(Profile p, PendingSightSave save)
    {
        var outcome = await save.TryAsync(Timeout.InfiniteTimeSpan);
        if (_closed)
        {
            return;
        }

        if (outcome == SaveOutcome.Saved && save.State is { } state && _profile?.Id == p.Id && _sightReads.CanSave)
        {
            _sightReads.Saved(state.Data);
            if (state.SetAsideAs is { } aside)
            {
                Show(InfoBarSeverity.Warning, "Your sight-reading could not be read", $"It was kept as {aside} in {HistoryDir}; this excerpt starts a new list.");
            }
        }
        else if (outcome != SaveOutcome.Saved)
        {
            Show(InfoBarSeverity.Error, _profile?.Id == p.Id ? "The excerpt was not saved" : $"{p.Name}: the excerpt was not saved", save.Error ?? "");
        }

        RefreshSight();
    }

    /// <summary>Next excerpt: a new one at the level now reached, in its ready state.</summary>
    private void NextExcerpt(PerformState perf)
    {
        if (perf.Stage is PerformStage.Ready or PerformStage.Finished)
        {
            _ = ShowExcerptAsync(perf);
        }
    }

    /// <summary>Listen on the report: the excerpt through the demo output with the cursor; never a pass. The report comes back after it.</summary>
    private async void OnSightListen(object sender, RoutedEventArgs e)
    {
        if (_perf is not { Stage: PerformStage.Finished, Sight: not null } || _score is not { } score || _demo.Active)
        {
            return;
        }

        DemoPlan plan;
        try
        {
            plan = new DemoPlan(score.Timeline.PerformancePlaybackNotes(), 1.0, Hands.Both, score.Timeline.PerformanceMeasureMarks(), score.Timeline.PerformancePedals(), null);
        }
        catch (Exception ex)
        {
            _log.Error("Sight-reading demo plan", ex);
            ReportFailure("Demo", ex);
            return;
        }

        _demoTake = null;
        await PlayDemoAsync(plan, "Listen (sight-reading report)", "the excerpt");
        _reportDismissed = false; // it shows again once the demo stops
        Refresh();
    }

    /// <summary>The report's marks on the excerpt: wrong notes in red, missed ones in orange.</summary>
    private void SightMarks(TempoSession tempo, Dictionary<string, Color> notes)
    {
        var report = tempo.Report(_played.Watermark);
        var missed = report.Grades.Where(g => g.Grade == TempoGrade.Missed).Select(g => g.Event).ToHashSet();
        for (var i = 0; i < tempo.Events.Count; i++)
        {
            var color = i < report.WrongPerEvent.Count && report.WrongPerEvent[i] > 0 ? SightWrongColor
                : missed.Contains(i) ? SightMissedColor
                : (Color?)null;
            if (color is { } c && _drawn.TryGetValue(tempo.Events[i], out var ev))
            {
                foreach (var id in ev.NoteIds)
                {
                    notes[id] = c;
                }
            }
        }
    }

    /// <summary>The report: accuracy, the timing line and what is marked on the excerpt.</summary>
    private static string SightReportText(TempoReport r)
    {
        var t = r.Timing;
        var wrongEvents = r.WrongPerEvent.Count(w => w > 0);
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.CurrentCulture, $"Accuracy   {r.Accuracy:P0} · {r.FirstTryEvents} of {r.TotalEvents} right the first time");
        sb.AppendLine(CultureInfo.CurrentCulture, $"Timing     {t.OnTime} on time, {t.Early} early, {t.Late} late, {t.Missed} missed");
        sb.Append(CultureInfo.CurrentCulture,
            $"Marked     {wrongEvents} with a wrong note (red), {t.Missed} missed (orange)");
        return sb.ToString();
    }

    // ---- Test mode ----

    /// <summary>
    /// The E2E's "Fake piano, sight-reads": silent until an excerpt begins, then it plays the excerpt Start shows (or the
    /// one shown) in tempo with one wrong note, an early, a late and a missed event (<see cref="FakePiano.InTempo"/>).
    /// </summary>
    private FakePianoScript FakeSightScript()
    {
        if ((_sightNext ?? _perf?.Sight) is not { } excerpt)
        {
            return new FakePianoScript([]);
        }

        var events = SightReading.Events(excerpt);
        var tempo = new TempoSession(events, null, excerpt.TempoBpm, 100, excerpt.Beats, [new TempoPoint(0, excerpt.TempoBpm)]);
        var pitches = tempo.Events.Select(ev => ev.Pitches).ToList();
        var wrong = Enumerable.Range(1, 24).Select(d => pitches[Math.Min(1, pitches.Count - 1)].Max() + d)
            .FirstOrDefault(pitch => pitch <= 108 && !pitches.Any(c => c.Contains(pitch)), 21);
        var steps = FakePiano.InTempo([.. Enumerable.Range(0, pitches.Count).Select(tempo.Due)], pitches, wrong);
        if (steps.Count == 0)
        {
            return new FakePianoScript([]);
        }

        _log.Info($"Fake piano sight-reads excerpt {excerpt.Identity} with a wrong {wrong}");
        var firstOnAt = steps[0].DelayMs;
        var before = Interlocked.Read(ref _lastTempoStart);
        var ons = 0;
        async Task Gate(CancellationToken token)
        {
            if (Interlocked.Increment(ref ons) != 1)
            {
                return;
            }

            while (Interlocked.Read(ref _lastTempoStart) == before)
            {
                await Task.Delay(10, token);
            }

            var wait = Interlocked.Read(ref _lastTempoStart) + firstOnAt - Now;
            if (wait > 0)
            {
                await Task.Delay((int)wait, token);
            }
        }

        return new FakePianoScript([steps[0] with { DelayMs = 0 }, .. steps.Skip(1)], Gate: Gate);
    }
}
