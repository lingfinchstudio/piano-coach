using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PianoCoach.Input;
using PianoCoach.Practice;
using PianoCoach.Score;
using Windows.UI;

namespace PianoCoach.App;

/// <summary>
/// The drills, opened from their Home cards: note reading (docs/ux.md "Note reading drill", backlog P3), a one-minute set
/// of notes and chords to read and play, and finding keys (docs/ux.md "Keyboard geography drill", P4), a one-minute set
/// of keys named in large type to find, with no score. Each kind's finished sets are saved per profile in its own file
/// and listed on Home and in 记录. They never touch a piece's history or stars.
/// </summary>
public sealed partial class MainWindow
{
    private static Color DrillWrongColor => ThemeTokens.Fixed("PcScoreErrInkColor");
    private const int DrillRightMs = 300;
    private const int DrillWrongMs = 600;

    private readonly DrillTrack _noteDrill = new(Strings.Get("NoteReading"), Strings.Get("NoteReadingWhat"), DrillLevels.Bank, (s, p) => s.DrillPath(p),
        Strings.Get("NoteReadingFresh"));

    private readonly DrillTrack _keyDrill = new(Strings.Get("FindingKeys"), Strings.Get("FindingKeysWhat"), KeyLevels.Bank, (s, p) => s.KeysPath(p),
        Strings.Get("FindingKeysFresh"));

    // The kind of drill on the drill screen: finding keys, else note reading.
    private bool _findingKeys;
    private NoteDrill? _drill;
    private int _drillGeneration;
    private int _drillTint;
    private DispatcherQueueTimer? _drillTimer;

    // The number (NoteDrill.Shown) of the prompt waiting for its answer, 0 while none is; the drill's fake piano waits for it.
    private int _drillOpen;

    /// <summary>Test mode only: a fixed seed, so the fake piano that reads notes knows the prompts (default 1).</summary>
    private static int? DrillSeed => !MidiInputService.FakePianoEnabled ? null
        : int.TryParse(Environment.GetEnvironmentVariable("PIANOCOACH_DRILL_SEED"), out var seed) ? seed : 1;

    /// <summary>Test mode only: PIANOCOACH_DRILL_SECONDS shortens the set.</summary>
    private static long DrillSetMs => MidiInputService.FakePianoEnabled
        && int.TryParse(Environment.GetEnvironmentVariable("PIANOCOACH_DRILL_SECONDS"), out var s) && s > 0 ? s * 1000L : NoteDrill.SetMs;

    /// <summary>One kind of drill: its levels, its wording and its sets, per profile in a file of its own.</summary>
    private sealed class DrillTrack(string title, string what, DrillBank bank, Func<ProfileStore, Profile, string> path, string fresh)
    {
        public string Title => title;

        /// <summary>The kind in a sentence: "note reading".</summary>
        public string What => what;

        public DrillBank Bank => bank;

        /// <summary>The Home card's line before the first set.</summary>
        public string Fresh => fresh;

        public Dictionary<string, DrillStore> Stores { get; } = [];

        /// <summary>The current profile's sets as read or last saved.</summary>
        public IReadOnlyList<DrillRecord> Read { get; set; } = [];

        public bool Loaded { get; set; }

        /// <summary>The sets could not be read: Start stays off until Try again reads them (never taken for no sets).</summary>
        public bool ReadFailed { get; set; }

        public bool Reading { get; set; }

        /// <summary>Only the newest read for the current profile is applied.</summary>
        public ReadGate Gate { get; } = new();

        public DrillStore StoreOf(ProfileStore profiles, Profile p)
        {
            if (!Stores.TryGetValue(p.Id, out var store))
            {
                store = new DrillStore(path(profiles, p));
                Stores[p.Id] = store;
            }

            return store;
        }
    }

    private DrillTrack Track => _findingKeys ? _keyDrill : _noteDrill;

    private DrillTrack[] DrillTracks => [_noteDrill, _keyDrill];

    /// <summary>The kind of drill <paramref name="store"/> keeps sets of, if it is one.</summary>
    private DrillTrack? TrackOf(DrillStore store) => DrillTracks.FirstOrDefault(t => t.Stores.ContainsValue(store));

    private void InitDrill()
    {
        _drillTimer = DispatcherQueue.CreateTimer();
        _drillTimer.Interval = TimeSpan.FromMilliseconds(100);
        _drillTimer.Tick += (_, _) => _log.Guard("Drill tick", OnDrillTick, ReportFailure);
        DrillStaff.RenderFailed += (_, reason) => StopUndrawableDrill(reason);
        _input.FakeDrillScript = () => FakeDrillScript(_noteDrill);
        _input.FakeKeysScript = () => FakeDrillScript(_keyDrill);
        RefreshDrillSets();
        InitEar();
        InitIntervals();
        InitSight();
    }

    /// <summary>A profile was chosen: its sets of each kind are read anew.</summary>
    private void LoadDrillSets(Profile p)
    {
        foreach (var track in DrillTracks)
        {
            _ = LoadDrillSetsAsync(track, p);
        }

        _ = LoadEarSetsAsync(p);
        _ = LoadIntervalSetsAsync(p);
        _ = LoadSightAsync(p);
    }

    private async Task LoadDrillSetsAsync(DrillTrack track, Profile p)
    {
        track.Read = [];
        track.Loaded = false;
        track.ReadFailed = false;
        track.Reading = true;
        var token = track.Gate.Begin(p.Id);
        RefreshDrillSets();
        try
        {
            var state = await track.StoreOf(_profiles, p).LoadAsync();
            if (_closed || !track.Gate.IsCurrent(token, _profile?.Id))
            {
                return;
            }

            track.Read = state.Sets;
            if (state.SetAsideAs is { } aside)
            {
                Show(InfoBarSeverity.Warning, Strings.Format("NSetsReadFailed", track.What), Strings.Format("NKeptAs", aside, HistoryDir));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            if (_closed || !track.Gate.IsCurrent(token, _profile?.Id))
            {
                return;
            }

            _log.Info($"{track.Title} sets could not be read: {ex.Message}");
            track.Reading = false;
            track.ReadFailed = true;
            ShowReadFailed(Strings.Format("NCouldNotReadSets", track.What), ex.Message, () => RetryDrillRead(track, p));
            RefreshDrillSets();
            return;
        }

        track.Reading = false;
        track.Loaded = true;
        RefreshDrillSets();
    }

    private void OnDrillRetry(object sender, RoutedEventArgs e)
    {
        if (_profile is { } p)
        {
            RetryDrillRead(ReferenceEquals(sender, KeysRetry) ? _keyDrill : _noteDrill, p);
        }
    }

    private void RetryDrillRead(DrillTrack track, Profile p)
    {
        if (track.Reading || !track.ReadFailed || _profile?.Id != p.Id)
        {
            return;
        }

        _log.Info($"{track.Title} sets are read again");
        _ = LoadDrillSetsAsync(track, p);
    }

    /// <summary>The current profile's sets of a kind: those read or saved, and those finished and not written yet (still saving, or failed and waiting for closing).</summary>
    private IReadOnlyList<DrillRecord> SetsOf(DrillTrack track) =>
        _profile is { } p ? _pendingSaves.WithUnsaved(track.StoreOf(_profiles, p), track.Read) : track.Read;

    /// <summary>The Home cards' last sets and the sets in 记录, newest first.</summary>
    private void RefreshDrillSets()
    {
        Refresh(_noteDrill, DrillHome, DrillStart, DrillRetry, DrillRecords);
        Refresh(_keyDrill, KeysHome, KeysStart, KeysRetry, KeysRecords);

        void Refresh(DrillTrack track, TextBlock home, Button start, Button retry, TextBlock records)
        {
            var sets = DrillHistory.NewestFirst(SetsOf(track)).ToList();
            home.Text = track.ReadFailed ? Strings.Get("SetsReadFailedRetry")
                : sets.Count > 0 ? Strings.Format("LastSet", DrillBrief(sets[0], track.Bank)) : track.Fresh;
            start.IsEnabled = track.Loaded;
            retry.Visibility = track.ReadFailed ? Visibility.Visible : Visibility.Collapsed;
            retry.IsEnabled = !track.Reading;
            records.Text = sets.Count == 0 ? Strings.Get("NoSetsYet")
                : string.Join("\n", sets.Take(20).Select(s => Strings.Format("DrillRecordLine", s.FinishedAt.ToLocalTime(), DrillBrief(s, track.Bank), s.Answered)));
        }
    }

    private void OnDrillStart(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && (b == DrillStart || b == KeysStart || b == EarStart || b == IntervalsStart))
        {
            _findingKeys = b == KeysStart; // Again keeps the kind
            _playItBack = b == EarStart;
            _hearIntervals = b == IntervalsStart;
        }

        RefreshIntervalScreenRead(); // the shared end of the screen follows the kind now played (M0 #385 R1)

        if (_hearIntervals)
        {
            StartIntervals();
        }
        else if (_playItBack)
        {
            StartEar();
        }
        else
        {
            StartDrill();
        }
    }

    private void OnDrillBack(object sender, RoutedEventArgs e) => GoBack();

    private void StartDrill()
    {
        var track = Track;
        if (!track.Loaded)
        {
            return; // Start is enabled only once the sets are read
        }

        var level = DrillHistory.StartLevel(SetsOf(track));
        _drill = new NoteDrill(level, DrillSeed is { } seed ? new Random(seed) : null, DrillSetMs, track.Bank);
        _drillGeneration++;
        _log.Info($"{track.Title} set started at level {level}");
        DrillStaff.Visibility = Shown(!_findingKeys);
        KeysPrompt.Visibility = Shown(_findingKeys);
        EarPrompt.Visibility = Visibility.Collapsed;
        KeysPromptText.Text = KeysCount.Text = "";
        AutomationProperties.SetName(KeysPromptText, "");
        DrillKeyboard.ShowOctaveNames = !_findingKeys; // finding keys: the keys are never named
        DrillSummaryPanel.Visibility = Visibility.Collapsed;
        DrillSummary.Text = "";
        DrillPlaying.Visibility = Visibility.Visible;
        DrillPlayed.Text = "";
        DrillTime.Value = 1;
        if (_screen != Screen.Drill)
        {
            ShowScreen(Screen.Drill);
        }
        else
        {
            PageTitle.Text = DrillTitle;
        }

        ShowDrillPrompt(); // the minute starts when its first prompt is drawn
    }

    /// <summary>
    /// Shows the next prompt. It is answered (keys count, its time runs) only once it is drawn; the set stops, unsaved, if
    /// it cannot be.
    /// </summary>
    private async void ShowDrillPrompt()
    {
        if (_drill is not { } d)
        {
            return;
        }

        Volatile.Write(ref _drillOpen, 0);
        if (d.Next(Now) is not { } prompt)
        {
            FinishDrill();
            return;
        }

        _drillTint++;
        DrillPlayed.Text = "";
        UpdateDrillStats();
        var generation = _drillGeneration;
        var shown = d.Bank == KeyLevels.Bank ? await ShowKeysPromptAsync(prompt) : await DrillStaff.ShowAsync(prompt, RenderDrill);
        if (_closed || generation != _drillGeneration || _drill != d || d.Prompt != prompt)
        {
            return;
        }

        _log.Guard("Drill prompt", () =>
        {
            if (shown == DrillShown.Failed)
            {
                StopUndrawableDrill(DrillStaff.Failure);
            }
            else if (shown == DrillShown.Drawn)
            {
                Advance(); // keys that went down before it was drawn do not answer it
                d.Drawn(Now);
                Volatile.Write(ref _drillOpen, d.Shown);
                _drillTimer?.Start();
            }
        }, ReportFailure);
    }

    /// <summary>Finding keys: the prompt in large type, answered once a frame with it has been drawn.</summary>
    private async Task<DrillShown> ShowKeysPromptAsync(DrillPrompt prompt)
    {
        KeysPromptText.Text = KeyPromptText(prompt.Label);
        AutomationProperties.SetName(KeysPromptText, Strings.Format("NKeysToFind", KeysPromptText.Text));
        UpdateKeysCount();
        await NextFrameAsync();
        return DrillShown.Drawn;
    }

    /// <summary>Completes once the window has drawn a frame after now.</summary>
    private static Task NextFrameAsync()
    {
        var drawn = new TaskCompletionSource();
        void OnRendering(object? sender, object e)
        {
            CompositionTarget.Rendering -= OnRendering;
            drawn.TrySetResult();
        }

        CompositionTarget.Rendering += OnRendering;
        return drawn.Task;
    }

    /// <summary>Finding keys: the quiet "2 of 4" under a prompt of more than one key.</summary>
    private void UpdateKeysCount()
    {
        if (_drill is { Prompt: { } p } d && d.Bank == KeyLevels.Bank)
        {
            var count = p.Pitches.Count;
            KeysCount.Text = count > 1 ? Strings.Format("NOfM", d.Found, count) : "";
        }
    }

    private Task<IReadOnlyList<SvgForDirect2D.Page>> RenderDrill(string xml, int width) =>
        _loader is { } loader ? loader.RenderAsync(xml, width) : throw new InvalidOperationException("Verovio is not ready.");

    /// <summary>A level name of the Practice library's drills ("Bass", "Wider range") in the app language.</summary>
    internal static string DrillLevelName(string english) => Strings.Get("Level" + string.Concat(english.Where(char.IsLetter)));

    /// <summary>"Every F#" (a finding-keys prompt) or a key's name, with ♯ and ♭, in the app language.</summary>
    private static string KeyPromptText(string label) =>
        label.StartsWith("Every ", StringComparison.Ordinal) ? Strings.Format("EveryKey", DrillPrompt.Show(label["Every ".Length..])) : DrillPrompt.Show(label);

    /// <summary>A note reading or finding keys set in one line, as on the Home card: "92 % · 1.4 s · Bass".</summary>
    private static string DrillBrief(DrillRecord s, DrillBank bank)
    {
        var level = DrillLevelName(bank.Name(s.EndLevel));
        return s.Accuracy is { } a && s.MedianMs is { } m
            ? Strings.Format("DrillBrief", Math.Round(a * 100), m / 1000.0, level)
            : Strings.Format("DrillBriefNoAnswers", level);
    }

    private void UpdateDrillStats()
    {
        if (_drill is not { } d)
        {
            return;
        }

        DrillLevelText.Text = Strings.Format("LevelHeading", d.Level, DrillLevelName(d.Bank.Name(d.Level)));
        DrillStats.Text = d.Answered == 0 ? "0" : $"{d.Answered} · {Math.Round(100.0 * d.RightFirstTry / d.Answered)} %";
    }

    /// <summary>A key went down on the drill screen (piano, computer keyboard or on-screen keys).</summary>
    private void OnDrillPlayed(int pitch, long time)
    {
        if (_drill is not { } d || Volatile.Read(ref _drillOpen) != d.Shown)
        {
            return; // no prompt drawn to answer
        }

        switch (d.Played(pitch, time))
        {
            case DrillAnswer.ChordNote:
                UpdateKeysCount();
                break;
            case DrillAnswer.Wrong wrong:
                DrillPlayed.Text = Strings.Format("YouPlayed", d.Bank == KeyLevels.Bank ? DrillPrompt.Show(NoteName(wrong.Played)) : NoteName(wrong.Played));
                var tint = ++_drillTint;
                DrillStaff.SetTint(DrillWrongColor);
                UpdateDrillStats();
                AfterDrill(DrillWrongMs, () =>
                {
                    if (tint == _drillTint)
                    {
                        DrillStaff.SetTint(null);
                    }
                });
                break;
            case DrillAnswer.Right right:
                Volatile.Write(ref _drillOpen, 0);
                _log.Debug($"Drill: {right.Prompt.Id} right in {right.ResponseMs} ms{(right.FirstTry ? "" : " after a miss")}" +
                    (right.LevelChange != 0 ? $", level {d.Level}" : ""));
                _drillTint++;
                DrillPlayed.Text = KeysCount.Text = "";
                DrillStaff.SetTint(CurrentColor);
                UpdateDrillStats();
                var generation = _drillGeneration;
                AfterDrill(DrillRightMs, () =>
                {
                    if (generation == _drillGeneration && _drill is not null)
                    {
                        ShowDrillPrompt();
                    }
                });
                break;
        }
    }

    private void OnDrillReleased(int pitch)
    {
        _drill?.Released(pitch);
        _intervals?.Released(pitch);
        UpdateKeysCount();
    }

    private async void AfterDrill(int ms, Action action)
    {
        await Task.Delay(ms);
        if (!_closed)
        {
            _log.Guard("Drill", action, ReportFailure);
        }
    }

    private void OnDrillTick()
    {
        var now = Advance(); // notes that arrived before the minute ended still count
        if (_drill is not { } d)
        {
            return;
        }

        if (d.IsOver(now))
        {
            FinishDrill();
            return;
        }

        DrillTime.Value = (double)d.RemainingMs(now) / DrillSetMs;
    }

    private void FinishDrill()
    {
        if (_drill is not { } d)
        {
            return;
        }

        _drillTimer?.Stop();
        _drill = null;
        _drillGeneration++;
        Volatile.Write(ref _drillOpen, 0);
        var track = Track;
        var set = d.Record(DateTimeOffset.Now);
        _log.Info($"{track.Title} set finished: {set.Answered} answered, {set.RightFirstTry} right at the first try, level {set.StartLevel} to {set.EndLevel}");
        _ = DrillStaff.ShowAsync(null, RenderDrill);
        DrillPlaying.Visibility = Visibility.Collapsed;
        DrillSummaryPanel.Visibility = Visibility.Visible;
        DrillTime.Value = 0;
        var missed = set.MostMissed();
        var show = track == _keyDrill ? KeyPromptText : (Func<string, string>)(s => s);
        DrillSummary.Text = set.Answered == 0 ? Strings.Get("NoPromptsAnswered")
            : string.Join("\n", new[]
            {
                Strings.Format("AnsweredRightFirst", set.Answered, Math.Round(set.Accuracy!.Value * 100)),
                Strings.Format("MedianSeconds", set.MedianMs!.Value / 1000.0),
                Strings.Format("LevelReached", DrillLevelName(track.Bank.Name(set.EndLevel))),
                missed.Count > 0 ? Strings.Format("MissedMost", string.Join(", ", missed.Select(m => $"{show(m.Key)} · {m.Value}"))) : "",
            }.Where(l => l.Length > 0));
        if (_profile is { } p && DrillHistory.IsValid(set))
        {
            // Closing waits for it (or asks), and until it is written it counts already: Again starts where it ended.
            var save = _pendingSaves.Add(new PendingDrillSave(track.StoreOf(_profiles, p), set));
            RefreshDrillSets();
            _ = SaveDrillSetAsync(track, p, save);
        }
    }

    private async Task SaveDrillSetAsync(DrillTrack track, Profile p, PendingDrillSave save)
    {
        var outcome = await save.TryAsync(Timeout.InfiniteTimeSpan);
        if (_closed)
        {
            return;
        }

        if (outcome == SaveOutcome.Saved && save.State is { } state && _profile?.Id == p.Id)
        {
            track.Read = state.Sets;
            track.Loaded = true;
            track.ReadFailed = false;
            if (state.SetAsideAs is { } aside)
            {
                Show(InfoBarSeverity.Warning, Strings.Format("NSetsReadFailed", track.What), Strings.Format("NKeptAsNewSetList", aside, HistoryDir));
            }
        }
        else if (outcome != SaveOutcome.Saved)
        {
            Show(InfoBarSeverity.Error, _profile?.Id == p.Id ? Strings.Format("NSetNotSaved", track.What) : Strings.Format("NOwnerSetNotSaved", p.Name, track.What),
                save.Error ?? "");
        }

        RefreshDrillSets();
    }

    /// <summary>A prompt could not be engraved or drawn: the set stops there and nothing of it is kept.</summary>
    private void StopUndrawableDrill(string reason)
    {
        if (_drill is null)
        {
            return;
        }

        _log.Info($"{Track.Title} set stopped, a prompt could not be drawn: {reason}; nothing kept");
        _drillTimer?.Stop();
        _drill = null;
        _drillGeneration++;
        Volatile.Write(ref _drillOpen, 0);
        _ = DrillStaff.ShowAsync(null, RenderDrill);
        DrillPlaying.Visibility = Visibility.Collapsed;
        DrillSummaryPanel.Visibility = Visibility.Visible;
        DrillTime.Value = 0;
        DrillSummary.Text = Strings.Get("DrillDrawFailed") + "\n" + reason;
    }

    /// <summary>Leaving the drill screen: an unfinished set is dropped, nothing of it kept.</summary>
    private void LeaveDrill()
    {
        LeaveEar();
        LeaveIntervals();
        if (_drill is null)
        {
            return;
        }

        _log.Info($"{Track.Title} set left before its end; nothing kept");
        _drillTimer?.Stop();
        _drill = null;
        _drillGeneration++;
        Volatile.Write(ref _drillOpen, 0);
        _ = DrillStaff.ShowAsync(null, RenderDrill);
    }

    /// <summary>
    /// The fake piano that reads notes or finds keys (test mode): it answers a drill of that kind like the next one this
    /// profile starts (same level and seed), each prompt only once it is shown; it misses the first prompt once, then
    /// plays the rest right.
    /// </summary>
    private FakePianoScript FakeDrillScript(DrillTrack track)
    {
        var drill = new NoteDrill(DrillHistory.StartLevel(SetsOf(track)), new Random(DrillSeed ?? 1), bank: track.Bank);
        var plan = DrillRehearsal.Plan(drill, 7, new HashSet<int> { 1 });
        var steps = new List<FakeStep>();
        var waits = new List<int>();
        foreach (var turn in plan)
        {
            if (turn.Wrong is { } wrong)
            {
                steps.Add(new(400, FakeStepKind.NoteOn, wrong, 70));
                waits.Add(turn.Shown);
                steps.Add(new(120, FakeStepKind.NoteOff, wrong));
            }

            var delay = turn.Wrong is null ? 400 : 700;
            foreach (var pitch in turn.Pitches)
            {
                steps.Add(new(delay, FakeStepKind.NoteOn, pitch, 80));
                waits.Add(turn.Shown);
                delay = 10;
            }

            delay = 100;
            foreach (var pitch in turn.Pitches)
            {
                steps.Add(new(delay, FakeStepKind.NoteOff, pitch));
                delay = 0;
            }
        }

        var next = 0;
        async Task Gate(CancellationToken token)
        {
            var shown = waits[Math.Min(next++, waits.Count - 1)];
            while (Volatile.Read(ref _drillOpen) != shown)
            {
                await Task.Delay(15, token).ConfigureAwait(false);
            }
        }

        return new FakePianoScript(steps, Gate: Gate);
    }
}
