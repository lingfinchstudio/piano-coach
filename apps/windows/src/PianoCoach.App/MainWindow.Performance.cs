using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Input;
using PianoCoach.Practice;
using PianoCoach.Score;

namespace PianoCoach.App;

/// <summary>
/// P20 (docs/ux.md "Performance"): a library piece played once from beginning to end as on stage. Its setup is fixed:
/// both hands, the whole piece, tempo mode at <see cref="Performance.TempoPercent"/> of the piece's settings, the count-in
/// and no clicks after it. The setup is never saved as the piece's settings. A finished performance is one History entry
/// and one take, both marked Performance; one that stops before its end is discarded.
/// </summary>
public sealed partial class MainWindow
{
    private const string PerformanceStopped = "The performance stopped. Nothing was saved.";

    private enum PerformStage
    {
        /// <summary>The profile's settings for the piece are being read; Begin stays off.</summary>
        Reading,

        /// <summary>The settings could not be read: Try again or Back. A failed read is never taken for no settings.</summary>
        ReadFailed,

        /// <summary>Set up and waiting for Begin.</summary>
        Ready,

        /// <summary>Begun: count-in, then playing. Nothing pauses it.</summary>
        Running,

        /// <summary>Every event was graded; the report shows.</summary>
        Finished,
    }

    /// <summary>The performance on the practice screen.</summary>
    private sealed class PerformState
    {
        public PerformStage Stage { get; set; } = PerformStage.Reading;

        /// <summary>The tempo it is played at, read once from the piece's settings.</summary>
        public int TempoPercent { get; set; } = 100;

        /// <summary>The id of its take and the one its History entry names; new at each Begin.</summary>
        public string? TakeId { get; set; }

        /// <summary>Whether a key was recorded since Begin, so a take exists for the History entry to name.</summary>
        public bool Played { get; set; }

        /// <summary>The sight-reading excerpt shown instead of a piece (MainWindow.SightReading.cs), or null for a performance.</summary>
        public SightExcerpt? Sight { get; set; }
    }

    /// <summary>The performance shown, or null for ordinary practice.</summary>
    private PerformState? _perf;

    /// <summary>Settings reads and retries apply only while current (profile, piece and request), else nothing is written (#354 R2).</summary>
    private readonly ReadGate _perfGate = new();
    private ContentDialog? _perfDialog;

    /// <summary>Whether the screen shows a performance's chrome, so ordinary practice gets its own back once.</summary>
    private bool _perfChrome;

    private Take? _pendingTake;
    private int _historyPlayGeneration;

    // ---- Entering and leaving ----

    /// <summary>Perform on a library piece's page: the performance screen in its ready state once the piece's settings are read.</summary>
    private void OnDetailPerform(object sender, RoutedEventArgs e)
    {
        if (_score is null || _selection.Loading || ScoreBox.SelectedItem is not ScoreEntry entry || !Equals(_selection.CurrentKey, entry) || IsScale(entry)
            || ReadStateFor(entry) == ReadState.Failed)
        {
            return;
        }

        if (_demo.Active)
        {
            _demoStoppedBy = "Perform";
            _demo.Stop();
        }

        _perfGate.Invalidate();
        EndPractice();
        var perf = new PerformState();
        _perf = perf;
        _practiceOpened = true;
        _log.Info($"Performance of \"{entry.Title}\" opened");
        ShowScreen(Screen.Practice);
        ResetPracticeView();
        ReadPerformSettings(perf);
    }

    private void OnPerformRetry(object sender, RoutedEventArgs e)
    {
        if (_perf is { Stage: PerformStage.ReadFailed, Sight: not null })
        {
            OnSightRetry(sender, e);
        }
        else if (_perf is { Stage: PerformStage.ReadFailed } perf)
        {
            ReadPerformSettings(perf);
        }
    }

    /// <summary>Reads this profile's settings for the piece; only a read still current sets the performance up.</summary>
    private async void ReadPerformSettings(PerformState perf)
    {
        perf.Stage = PerformStage.Reading;
        RefreshPerformance();
        if (_profile is not { } p || PieceSettingsKey is not { } key)
        {
            perf.Stage = PerformStage.ReadFailed;
            RefreshPerformance();
            return;
        }

        var token = _perfGate.Begin(p.Id, key);
        await Task.Yield(); // the read completes later, like the stores' reads: the screen may have changed meanwhile
        if (_closed || !_perfGate.IsCurrent(token, _profile?.Id, PieceSettingsKey) || !ReferenceEquals(_perf, perf) || perf.Stage != PerformStage.Reading)
        {
            _log.Info("Performance settings read dropped: no longer current");
            return;
        }

        if (!_historyLoaded || _historyReadFailed)
        {
            // Both reads make the piece Ready: a failed history is read again, one still loading is waited for.
            await (_historyReadFailed ? LoadHistoryAsync() : _historyRead);
            if (_closed || !_perfGate.IsCurrent(token, _profile?.Id, PieceSettingsKey) || !ReferenceEquals(_perf, perf) || perf.Stage != PerformStage.Reading)
            {
                _log.Info("Performance history read dropped: no longer current");
                return;
            }

            if (!_historyLoaded || _historyReadFailed)
            {
                _log.Info("Performance cannot begin: the practice history could not be read");
                perf.Stage = PerformStage.ReadFailed;
                RefreshPerformance();
                return;
            }
        }

        var settings = PieceSettingsStore.For(p.Id, key);
        if (PieceSettingsStore.ReadFailed)
        {
            _log.Info($"Performance settings could not be read: {PieceSettingsStore.LastError}");
            perf.Stage = PerformStage.ReadFailed;
            RefreshPerformance();
            return;
        }

        if (SettingsReadFailed)
        {
            ApplyPieceSettings(); // read now: the file wins over the card
        }

        SetUpPerformance(perf, Performance.TempoPercent(settings));
    }

    /// <summary>The ready state: the fixed setup, the score at its first page, Begin. Nothing is remembered as the piece's settings.</summary>
    private void SetUpPerformance(PerformState perf, int percent)
    {
        EndPractice();
        _rhythmRun = false;
        perf.TempoPercent = percent;
        perf.Stage = PerformStage.Ready;
        perf.TakeId = null;
        perf.Played = false;
        try
        {
            _tempo = PerformanceTempo(percent, register: true);
            _log.Info($"Performance ready: {(_selection.CurrentKey as ScoreEntry)?.Title}, whole piece, both hands, {percent}%");
        }
        catch (ArgumentException ex)
        {
            Show(InfoBarSeverity.Warning, NothingToPractice, ex.Message);
        }

        _historySaved = false;
        _setup = _selection.CurrentKey is ScoreEntry entry
            ? new SessionSetup(CurrentStore, ScoreIdOf(entry), entry.Title, nameof(Hands.Both), null, PracticeSession.DefaultGoal, percent)
            : null;
        Score.ResumeFollow(jump: false);
        ResetPracticeView();
    }

    /// <summary>The performance's tempo run: every event of both hands in performance order, the piece's count-in (R14).</summary>
    /// <param name="register">Whether its events are the ones drawn and recorded (false for the fake piano's script).</param>
    private TempoSession PerformanceTempo(int percent, bool register)
    {
        var score = _score!;
        var events = new List<PracticeEvent>();
        foreach (var ev in score.Timeline.ExpectedEvents(Hands.Both))
        {
            var pe = ToPractice(ev);
            if (register)
            {
                _drawn[pe] = ev;
                _takeIndex[pe] = events.Count;
            }

            events.Add(pe);
        }

        ReadClickTrack();
        TempoPoint[] map = [.. score.Timeline.TempoMap.Select(t => new TempoPoint(t.Quarter, t.Bpm))];
        return new TempoSession(events, null, score.Timeline.Tempo, percent, CountInBeats(events), map);
    }

    private async void OnPerformBegin(object sender, RoutedEventArgs e)
    {
        if (_perf is not { Stage: PerformStage.Ready } perf || !CanBegin(perf) || _tempo is not { Started: false } tempo || _demo.Active || _selection.Loading)
        {
            return;
        }

        PerformBegin.IsEnabled = false;
        if (await _metronome.OpenAsync() is { } problem)
        {
            Show(InfoBarSeverity.Warning, "Metronome", problem);
        }

        if (!ReferenceEquals(_perf, perf) || perf.Stage != PerformStage.Ready || !ReferenceEquals(_tempo, tempo) || tempo.Started || _demo.Active || _selection.Loading)
        {
            RefreshPerformance();
            return;
        }

        perf.Stage = PerformStage.Running;
        perf.TakeId = perf.Sight is null ? Guid.NewGuid().ToString("N") : null;
        perf.Played = false;
        _log.Info(perf.Sight is { } excerpt ? $"Sight-reading began: level {excerpt.Level}, metronome {(TempoClicksOn ? "on" : "off")}" : $"Performance began at {perf.TempoPercent}%");
        StartTempo(tempo);
        Refresh();
    }

    /// <summary>Every event was graded: the report shows and the performance is saved (by <see cref="SaveFinishedSession"/>).</summary>
    private void PerformanceFinished(PerformState perf)
    {
        perf.Stage = PerformStage.Finished;
        _perfDialog?.Hide();
        if (perf.Sight is { } excerpt)
        {
            SightFinished(excerpt);
            return;
        }

        _log.Info("Performance finished");
    }

    /// <summary>A performance begins once the piece's reads are done; a sight-reading excerpt once the profile's excerpts are read.</summary>
    private bool CanBegin(PerformState perf) => perf.Sight is null ? PieceReadState == ReadState.Ready : _sightReads.CanSave;

    /// <summary>A History entry marked Performance, never a ladder record; it names the take if one was recorded.</summary>
    private void SavePerformance(PerformState perf, SessionSetup s)
    {
        if (_tempo is not { } tempo)
        {
            return;
        }

        var entry = PracticeHistory.FromPerformance(Guid.NewGuid().ToString("N"), s.ScoreId, s.ScoreTitle, tempo.TempoPercent, tempo.Report(_played.Watermark),
            DateTimeOffset.Now, perf.Played ? perf.TakeId : null);
        if (entry is null)
        {
            return;
        }

        _historySaved = true;
        if (s.Store == CurrentStore)
        {
            ShowStars(entry);
        }

        if (s.Store is { } store)
        {
            var save = _pendingSaves.Add(new PendingSave(store, entry)); // the store reads the history before it writes
            _ = LeaveSaveAsync(save);
            if (entry.TakeId is { } id)
            {
                // The take seals when every key is up, before or after this: it is written only after this entry.
                if (_performanceTakes.Remove(id, out var sealedTake))
                {
                    _ = TakeSaveAsync(_pendingSaves.Add(new PendingTakeSave(sealedTake.Store, sealedTake.Take, save)), sealedTake.Run);
                }
                else
                {
                    _performanceSaves[id] = save;
                }
            }
        }
    }

    // A performance's take and its History entry, whichever comes first, wait here for the other.
    private readonly Dictionary<string, (TakeStore Store, Take Take, int Run)> _performanceTakes = [];
    private readonly Dictionary<string, PendingSave> _performanceSaves = [];

    /// <summary>A performance's take is written after its History entry, never without one (docs/ux.md "Performance").</summary>
    private void PerformanceTake(string id, TakeStore store, Take take, int run)
    {
        if (_performanceSaves.Remove(id, out var save))
        {
            _ = TakeSaveAsync(_pendingSaves.Add(new PendingTakeSave(store, take, save)), run);
        }
        else
        {
            _performanceTakes[id] = (store, take, run);
        }
    }

    /// <summary>End asks first; playing goes on while it asks.</summary>
    private async void OnPerformEnd(object sender, RoutedEventArgs e)
    {
        if (_perf is not { Stage: PerformStage.Running } perf || _perfDialog is not null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
            Title = Strings.Get(perf.Sight is null ? "EndPerformanceTitle" : "EndExcerptTitle"),
            Content = Strings.Get("WillNotBeSaved"),
            PrimaryButtonText = Strings.Get("End"),
            CloseButtonText = Strings.Get("KeepPlaying"),
            DefaultButton = ContentDialogButton.Close,
        };
        _perfDialog = dialog;
        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            _perfDialog = null;
        }

        if (result == ContentDialogResult.Primary && ReferenceEquals(_perf, perf) && perf.Stage == PerformStage.Running)
        {
            StopPerformance("ended by the player", banner: false);
        }
    }

    /// <summary>
    /// Stops a performance under way and discards it (no History entry, no take): back to its ready state. Unless the
    /// player ended it, a banner says nothing was saved.
    /// </summary>
    private void StopPerformance(string why, bool banner)
    {
        if (_perf is not { Stage: PerformStage.Running } perf)
        {
            return;
        }

        Advance(); // input that arrived before the stop counts: it may have finished the performance
        if (perf.Stage != PerformStage.Running)
        {
            return;
        }

        _perfDialog?.Hide();
        _log.Info($"{(perf.Sight is null ? "Performance" : "Sight-reading")} stopped ({why}); nothing was saved");
        if (perf.Sight is null)
        {
            SetUpPerformance(perf, perf.TempoPercent); // the pass not ended is dropped with its take
        }
        else
        {
            SetUpSight(perf); // the same excerpt, ready again
        }

        if (banner)
        {
            Show(InfoBarSeverity.Warning, "", perf.Sight is null ? PerformanceStopped : SightStopped);
        }
    }

    /// <summary>Perform again: a new performance with the same setup, after a report; for sight-reading, the next excerpt.</summary>
    private void PerformAgain(PerformState perf)
    {
        if (perf.Sight is not null)
        {
            NextExcerpt(perf);
        }
        else if (perf.Stage is PerformStage.Ready or PerformStage.Finished)
        {
            SetUpPerformance(perf, perf.TempoPercent);
        }
    }

    /// <summary>The practice is set up again (another piece, profile or setting): a performance shown gives way, one under way is discarded.</summary>
    private void DropPerformance(string why)
    {
        if (_perf is not { } perf)
        {
            return;
        }

        _perf = null;
        _perfGate.Invalidate();
        _perfDialog?.Hide();
        _log.Info($"{(perf.Sight is null ? "Performance" : "Sight-reading")} left: {why}");
        if (perf.Stage == PerformStage.Running)
        {
            Show(InfoBarSeverity.Warning, "", perf.Sight is null ? PerformanceStopped : SightStopped);
        }

        if (perf.Sight is not null)
        {
            _sightDraw++; // an excerpt still being drawn for it is dropped
            EndPractice();
            RestorePieceScore();
        }
    }

    /// <summary>Leaving the performance screen: the piece's own practice comes back, as its settings say.</summary>
    private void LeavePerformance()
    {
        if (_perf is null)
        {
            return;
        }

        DropPerformance("left the performance screen");
        NewSession();
    }

    // ---- The screen ----

    /// <summary>
    /// Distraction-free: the transport, settings chip and score tools give way to the performance's line and Begin, and
    /// while it runs the top bar has only the title, the piano dot and End. The keyboard shows only without a piano.
    /// </summary>
    private void RefreshPerformance()
    {
        var performing = _perf is not null && _screen == Screen.Practice;
        var stage = _perf?.Stage;
        var running = performing && stage == PerformStage.Running;
        Transport.Visibility = Shown(!performing);
        PerformBar.Visibility = Shown(performing && stage is PerformStage.Reading or PerformStage.ReadFailed or PerformStage.Ready);
        PerformEnd.Visibility = Shown(running);
        if (_screen == Screen.Practice)
        {
            PracticeChip.Visibility = PracticeMore.Visibility = Shown(!performing);
            PracticeBack.Visibility = Shown(!running);
        }

        ReportAgain.Content = !performing ? Strings.Get("Again") : _perf!.Sight is null ? Strings.Get("PerformAgain") : Strings.Get("NextExcerpt");
        var sight = performing && _perf!.Sight is not null;
        ReportListen.Visibility = Shown(sight && stage == PerformStage.Finished);
        SightMetronome.Visibility = Shown(sight && stage == PerformStage.Ready);
        if (performing)
        {
            KeyboardPanel.Visibility = Shown(!_keyboardForPiano);
        }
        else if (_perfChrome)
        {
            KeyboardPanel.Visibility = Shown(KeyboardToggle.IsChecked == true);
        }

        _perfChrome = performing;
        if (!performing)
        {
            return;
        }

        PerformLine.Text = sight ? SightLine(stage)
            : stage switch
            {
                PerformStage.Reading => Strings.Get("ReadingPieceSettings"),
                PerformStage.ReadFailed => Strings.Get("PieceSettingsReadFailed"),
                _ => PerformSetupText(),
            };
        PerformBegin.Visibility = Shown(stage is PerformStage.Reading or PerformStage.Ready);
        PerformBegin.IsEnabled = stage == PerformStage.Ready && CanBegin(_perf!) && _tempo is { Started: false } && !_demo.Active && !_selection.Loading;
        PerformRetry.Visibility = PerformBack.Visibility = Shown(stage == PerformStage.ReadFailed);
        PerformRetry.IsEnabled = !sight || !_sightReads.Reading;
    }

    /// <summary>"Level 2 · ♩ = 66 · look it over, then Begin", or why it cannot begin.</summary>
    private string SightLine(PerformStage? stage) =>
        _sightReads.Failed ? "Your sight-reading could not be read."
        : stage == PerformStage.Reading || _perf?.Sight is not { } excerpt ? "Making a new excerpt…"
        : $"Level {excerpt.Level} · ♩ = {excerpt.TempoBpm} · look it over, then Begin";

    /// <summary>"Whole piece · both hands · 90 % (♩ = 108)".</summary>
    private string PerformSetupText()
    {
        var percent = _perf?.TempoPercent ?? 100;
        return _tempo is { } tempo
            ? $"Whole piece · both hands · {percent} % (♩ = {tempo.Bpm:0})"
            : $"Whole piece · both hands · {percent} %";
    }

    /// <summary>Perform shows for library pieces, not scales, and works once the piece has loaded.</summary>
    private void SyncDetailPerform()
    {
        var entry = ScoreBox.SelectedItem as ScoreEntry;
        DetailPerform.Visibility = Shown(entry is not null && !IsScale(entry));
        // Open while the reads are under way (Begin waits for them), off once one has failed (docs/ux.md #369).
        DetailPerform.IsEnabled = entry is not null && _score is not null && !_selection.Loading && Equals(_selection.CurrentKey, entry)
            && ReadStateFor(entry) != ReadState.Failed;
    }

    // ---- History: the performance's take ----

    /// <summary>Play shows for a selected performance whose take still exists.</summary>
    private async void RefreshHistoryPlay()
    {
        HistoryPlayTake.IsEnabled = false;
        var generation = ++_historyPlayGeneration;
        if (HistoryList.SelectedItem is not HistoryRow { Entry: { Performance: true, TakeId: { } takeId } entry } || CurrentTakeStore is not { } store)
        {
            return;
        }

        try
        {
            var state = await store.LoadAsync(entry.ScoreId);
            if (!_closed && generation == _historyPlayGeneration && store == CurrentTakeStore)
            {
                HistoryPlayTake.IsEnabled = state.Takes.Any(t => t.Id == takeId);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _log.Info($"The takes of {entry.ScoreId} could not be read for History: {ex.Message}");
        }
    }

    /// <summary>Plays the selected performance's take on its piece's practice screen (loading the piece first if needed).</summary>
    private async void OnHistoryPlayTake(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not HistoryRow { Entry: { Performance: true, TakeId: { } takeId } entry } || CurrentTakeStore is not { } store)
        {
            return;
        }

        Take? take;
        try
        {
            take = (await store.LoadAsync(entry.ScoreId)).Takes.FirstOrDefault(t => t.Id == takeId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Show(InfoBarSeverity.Error, "Could not read the takes of this piece", ex.Message);
            return;
        }

        if (_closed || store != CurrentTakeStore)
        {
            return;
        }

        if (take is null)
        {
            HistoryPlayTake.IsEnabled = false;
            Show(InfoBarSeverity.Informational, "This take is no longer kept", "Its History entry stays.");
            return;
        }

        if (Scores.FirstOrDefault(s => ScoreIdOf(s) == entry.ScoreId) is not { } piece)
        {
            Show(InfoBarSeverity.Informational, "The piece is no longer in the library", "Its take cannot be played without its score.");
            return;
        }

        if (_score is not null && !_selection.Loading && Equals(_selection.CurrentKey, piece))
        {
            ScoreBox.SelectedItem = piece;
            PlayTakeFromDetail(take, compare: false);
            return;
        }

        _pendingTake = take;
        OpenPractice(piece); // the take plays once the piece has loaded
    }

    /// <summary>After a piece loads: the History take that waited for it plays.</summary>
    private void PlayPendingTake(ScoreEntry loaded)
    {
        if (_pendingTake is { } take && take.ScoreId == ScoreIdOf(loaded))
        {
            _pendingTake = null;
            if (_screen == Screen.Practice && !_demo.Active)
            {
                PlayTake(take, compare: false);
            }
        }
    }

    // ---- Test mode ----

    /// <summary>
    /// The E2E's "Fake piano, performs": silent until a performance begins, then it plays that performance at its tempo
    /// with one wrong note, an early, a late and a missed event (<see cref="FakePiano.InTempo"/>). Its first note waits for
    /// the next tempo start and keeps its time after it; the rest follow from there.
    /// </summary>
    private FakePianoScript FakePerformScript()
    {
        if (_score is null || _selection.Loading || _selection.CurrentKey is not ScoreEntry entry || IsScale(entry) || _profile is not { } p)
        {
            return new FakePianoScript([]);
        }

        var settings = PieceSettingsStore.For(p.Id, ScoreIdOf(entry));
        if (PieceSettingsStore.ReadFailed)
        {
            return new FakePianoScript([]);
        }

        TempoSession tempo;
        try
        {
            tempo = PerformanceTempo(Performance.TempoPercent(settings), register: false);
        }
        catch (ArgumentException)
        {
            return new FakePianoScript([]);
        }

        var pitches = tempo.Events.Select(ev => ev.Pitches).ToList();
        var wrong = Enumerable.Range(1, 24).Select(d => pitches[Math.Min(1, pitches.Count - 1)].Max() + d)
            .FirstOrDefault(pitch => pitch <= 108 && !pitches.Any(c => c.Contains(pitch)), 21);
        var steps = FakePiano.InTempo([.. Enumerable.Range(0, pitches.Count).Select(tempo.Due)], pitches, wrong);
        if (steps.Count == 0)
        {
            return new FakePianoScript([]);
        }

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
