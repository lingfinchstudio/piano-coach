using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PianoCoach.Input;
using PianoCoach.Playback;
using PianoCoach.Practice;

namespace PianoCoach.App;

/// <summary>
/// Intervals and chords (docs/ux.md "Intervals and chords", backlog P15 part 1): an interval or a triad is played and
/// then answered on the piano. It runs on the Play it back screen and shares its sound: the player, the lead, the stop
/// when the window goes to the background and Replay. Its sets are saved per profile in their own file and listed on
/// Home and in 记录 with the accuracy per kind.
/// </summary>
public sealed partial class MainWindow
{
    private readonly Dictionary<string, IntervalStore> _intervalStores = [];
    private IReadOnlyList<IntervalRecord> _intervalRead = [];
    private bool _intervalLoaded;

    // The sets could not be read: Start stays off until Try again reads them, and nothing is saved over the file.
    private bool _intervalReadFailed;
    private bool _intervalReading;
    private readonly ReadGate _intervalGate = new();

    // The drill screen runs an Intervals and chords set (before _playItBack and the drills).
    private bool _hearIntervals;
    private IntervalDrill? _intervals;

    // The number (IntervalDrill.Shown) of the prompt waiting to be answered, 0 while none is; the fake piano waits for it.
    private int _intervalOpen;

    private static int IntervalPrompts => EarPhrases == EarDrill.Phrases ? IntervalDrill.Prompts : EarPhrases;

    private void InitIntervals()
    {
        _input.FakeIntervalsScript = FakeIntervalsScript;
        RefreshIntervalSets();
    }

    private IntervalStore IntervalStoreOf(Profile p)
    {
        if (!_intervalStores.TryGetValue(p.Id, out var store))
        {
            store = new IntervalStore(_profiles.IntervalsPath(p));
            _intervalStores[p.Id] = store;
        }

        return store;
    }

    /// <summary>A profile was chosen: its Intervals and chords sets are read anew; Start waits for them (the level carries over).</summary>
    private async Task LoadIntervalSetsAsync(Profile p)
    {
        _intervalRead = [];
        _intervalLoaded = false;
        _intervalReadFailed = false;
        _intervalReading = true;
        var token = _intervalGate.Begin(p.Id);
        RefreshIntervalSets();
        try
        {
            var state = await IntervalStoreOf(p).LoadAsync();
            if (_closed || !_intervalGate.IsCurrent(token, _profile?.Id))
            {
                return;
            }

            _intervalRead = state.Sets;
            if (state.SetAsideAs is { } aside)
            {
                Show(InfoBarSeverity.Warning, Strings.Format("NSetsReadFailed", Strings.Get("IntervalsAndChords")), Strings.Format("NKeptAs", aside, HistoryDir));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            if (_closed || !_intervalGate.IsCurrent(token, _profile?.Id))
            {
                return;
            }

            _log.Info($"Intervals and chords sets could not be read: {ex.Message}");
            _intervalReading = false;
            _intervalReadFailed = true;
            ShowReadFailed(Strings.Format("NCouldNotReadSets", Strings.Get("IntervalsAndChords")), ex.Message, () => RetryIntervalRead(p));
            RefreshIntervalSets();
            return;
        }

        _intervalReading = false;
        _intervalLoaded = true;
        RefreshIntervalSets();
    }

    private void OnIntervalsRetry(object sender, RoutedEventArgs e)
    {
        if (_profile is { } p)
        {
            RetryIntervalRead(p);
        }
    }

    private void RetryIntervalRead(Profile p)
    {
        if (_intervalReading || !_intervalReadFailed || _profile?.Id != p.Id)
        {
            return;
        }

        _log.Info("Intervals and chords sets are read again");
        _ = LoadIntervalSetsAsync(p);
    }

    private IReadOnlyList<IntervalRecord> IntervalSets =>
        _profile is { } p ? _pendingSaves.WithUnsaved(IntervalStoreOf(p), _intervalRead) : _intervalRead;

    private void RefreshIntervalSets()
    {
        var sets = IntervalHistory.NewestFirst(IntervalSets).ToList();
        IntervalsHome.Text = _intervalReadFailed ? Strings.Get("SetsReadFailedShort")
            : sets.Count > 0 ? Strings.Format("LastSet", SetBrief(sets[0].RightFirstTry, sets[0].Answered, sets[0].EndLevel)) : Strings.Get("IntervalsFresh");
        IntervalsStart.IsEnabled = _intervalLoaded;
        IntervalsRetry.Visibility = Shown(_intervalReadFailed);
        IntervalsRetry.IsEnabled = !_intervalReading;
        var accuracy = IntervalAccuracy.Of(sets);
        IntervalsAccuracy.Text = string.Join("\n", accuracy.Select(a => $"{KindLabel(a.Label)}    {a.Percent} %    {a.Right}/{a.Heard}"));
        IntervalsAccuracy.Visibility = Shown(accuracy.Count > 0);
        IntervalsRecords.Text = sets.Count == 0 ? Strings.Get("NoSetsYet")
            : string.Join("\n", sets.Take(20).Select(s => Strings.Format(s.Replays == 1 ? "RecordLineReplay" : "RecordLineReplays",
                s.FinishedAt.ToLocalTime(), SetBrief(s.RightFirstTry, s.Answered, s.EndLevel), s.Replays)));
        RefreshIntervalScreenRead();
    }

    /// <summary>The drill screen's end of an Intervals and chords set: Again only once the sets are read, else the notice with Try again and Back.</summary>
    private void RefreshIntervalScreenRead()
    {
        var end = DrillEnd.Of(_hearIntervals, _intervals is not null, _intervalReadFailed, _intervalLoaded);
        DrillReadNotice.Visibility = Shown(end.ReadNotice);
        DrillReadRetry.IsEnabled = !_intervalReading;
        DrillAgain.IsEnabled = end.AgainEnabled;
    }

    private void StartIntervals()
    {
        if (!_intervalLoaded)
        {
            return; // Start is enabled only once the sets are read
        }

        _demo.Stop(); // a practice demo never sounds over a prompt
        var level = IntervalHistory.StartLevel(IntervalSets);
        _intervals = new IntervalDrill(level, DrillSeed is { } seed ? new Random(seed) : null, IntervalPrompts);
        _earPlay++;
        _log.Info($"Intervals and chords set started at level {level}");
        DrillStaff.Visibility = Visibility.Collapsed;
        KeysPrompt.Visibility = Visibility.Collapsed;
        EarPrompt.Visibility = Visibility.Visible;
        DrillSummaryPanel.Visibility = Visibility.Collapsed;
        DrillSummary.Text = "";
        RefreshIntervalScreenRead();
        DrillPlaying.Visibility = Visibility.Visible;
        DrillPlayed.Text = "";
        DrillTime.Value = 0;
        if (_screen != Screen.Drill)
        {
            ShowScreen(Screen.Drill);
        }
        else
        {
            PageTitle.Text = DrillTitle;
        }

        NextInterval();
    }

    private void NextInterval()
    {
        if (_intervals is not { } d)
        {
            return;
        }

        Volatile.Write(ref _intervalOpen, 0);
        if (d.Next() is not { } prompt)
        {
            FinishIntervals();
            return;
        }

        DrillPlayed.Text = "";
        EarStarts.Text = Strings.Format(prompt.Together ? "LowestNote" : "StartsOn", DrillPrompt.Show(prompt.Given.Name));
        _ = DrillStaff.ShowAsync(null, RenderDrill);
        DrillStaff.Visibility = Visibility.Collapsed;
        UpdateIntervals();
        PlayInterval();
    }

    /// <summary>Plays the open prompt after a short lead, on the piano when one is connected, else on this PC (D8): up and down as quarter notes, together held for two beats.</summary>
    private async void PlayInterval()
    {
        if (_intervals is not { Prompt: { } prompt } d)
        {
            return;
        }

        var play = ++_earPlay;
        _earPlaying = true;
        _earFailure = null;
        Volatile.Write(ref _intervalOpen, 0);
        UpdateIntervals();
        await Task.Delay(EarLeadMs);
        if (_closed || play != _earPlay || _intervals != d || _earPlayer is not { } player)
        {
            return;
        }

        if (!_windowShown)
        {
            InterruptPhrase(); // hidden during the lead: it waits for Replay
            return;
        }

        var pianoOut = _input.ConnectedOut is { } o && o == _connectedOut ? o : null;
        var actions = new List<DemoAction>();
        for (var i = 0; i < prompt.Pitches.Count; i++)
        {
            var on = prompt.Together ? 0 : i * IntervalDrill.BeatMs;
            var off = prompt.Together ? IntervalDrill.TogetherBeats * IntervalDrill.BeatMs : (i + 0.9) * IntervalDrill.BeatMs;
            actions.Add(new(on, DemoActionKind.NoteOn, prompt.Pitches[i], []));
            actions.Add(new(off, DemoActionKind.NoteOff, prompt.Pitches[i], []));
        }

        _earStarted = play;
        _log.Debug($"Prompt {d.Shown} played {(pianoOut is null ? "on this PC" : "on the piano")}");
        try
        {
            await player.StartAsync(DemoPlan.FromActions(actions), pianoOut is null ? null : new PianoDemoOutput(pianoOut));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            _earFailure ??= ex; // its Stopped follows and stops the set
        }
    }

    /// <summary>A prompt's sound ended (see <see cref="OnPhraseStopped"/>): played to its end the answer starts now.</summary>
    private void OnIntervalSoundStopped(IntervalDrill d)
    {
        if (!_earPlaying || _earStarted != _earPlay)
        {
            return;
        }

        _earPlaying = false;
        if (_earFailure is { } failure)
        {
            StopIntervals($"The prompt could not be played, so this set was stopped and not saved.\n{failure.Message}");
            return;
        }

        if (_input.ConnectedFakePiano is { } piano)
        {
            // Test mode: the stuck-note check the E2E reads; a played prompt ends with sustain off, then All Notes Off.
            var sent = piano.Received;
            var released = sent.Count >= 2 && sent[^2].SequenceEqual(new byte[] { 0xB0, 64, 0 }) && sent[^1].SequenceEqual(new byte[] { 0xB0, 123, 0 });
            _log.Info($"Prompt {d.Shown} {(released ? "released on the piano: sustain off, all notes off" : "NOT released on the piano")}");
        }

        d.Listened(Now);
        Volatile.Write(ref _intervalOpen, d.Shown);
        UpdateIntervals();
    }

    /// <summary>The window went to the background while a prompt sounded or was about to: it waits for Replay, which is not counted.</summary>
    private void InterruptInterval(IntervalDrill d)
    {
        if (!_earPlaying)
        {
            return;
        }

        _earPlaying = false;
        _earPlay++;
        _earPlayer?.Stop();
        d.Interrupted();
        _log.Info($"Prompt {d.Shown} stopped: the window was hidden");
        UpdateIntervals();
    }

    private void ReplayInterval(IntervalDrill d)
    {
        if (d.Prompt is null || _earPlaying)
        {
            return; // nothing to replay, or it is playing now
        }

        d.Replay();
        DrillPlayed.Text = "";
        PlayInterval();
    }

    private async void ShowIntervalNotes(IntervalDrill d)
    {
        if (d.Prompt is not { } prompt || d.NotesShown)
        {
            return;
        }

        d.ShowNotes();
        UpdateIntervals();
        DrillStaff.Visibility = Visibility.Visible;
        var shown = await DrillStaff.ShowAsync(IntervalScore.MusicXml(prompt), prompt.Notes.Count, IntervalScore.NoteId, Strings.Get("NNotesAsked"), RenderDrill);
        if (shown == DrillShown.Failed && _intervals == d && d.Prompt == prompt)
        {
            DrillStaff.Visibility = Visibility.Collapsed;
            Show(InfoBarSeverity.Warning, Strings.Get("NNotesNotDrawn"), DrillStaff.Failure);
        }
    }

    private void UpdateIntervals()
    {
        if (_intervals is not { } d)
        {
            return;
        }

        DrillLevelText.Text = Strings.Format("LevelHeading", d.Level, DrillLevelName(IntervalLevels.Name(d.Level)));
        DrillStats.Text = Strings.Format("NOfM", d.Answered, IntervalPrompts);
        DrillTime.Value = (double)d.Answered / IntervalPrompts;
        EarStatus.Foreground = new SolidColorBrush(ThemeTokens.Fixed("PcScoreInkColor"));
        EarStatus.Text = d.Prompt is null ? "" : Strings.Get(_earPlaying ? "ListenEllipsis" : d.Answering ? "YourTurn" : "StoppedReplay");
        EarCount.Text = d.Answering && d.Count > 0 ? Strings.Format("NOfM", d.Count, d.Prompt!.Pitches.Count) : "";
        EarReplay.IsEnabled = d.Prompt is not null && !_earPlaying;
        EarShowNotes.IsEnabled = d.Prompt is not null && !d.NotesShown;
    }

    /// <summary>A key went down while an Intervals and chords set runs; also while the sound plays, so a key held from then blocks a chord.</summary>
    private void OnIntervalPlayed(int pitch, long time)
    {
        if (_intervals is not { } d)
        {
            return;
        }

        switch (d.Played(pitch, time))
        {
            case IntervalAnswer.Progress:
                UpdateIntervals();
                break;
            case IntervalAnswer.Wrong wrong:
                DrillPlayed.Text = Strings.Format("YouPlayed", NoteName(wrong.Played));
                DrillStaff.SetTint(DrillWrongColor);
                UpdateIntervals();
                break;
            case IntervalAnswer.Right right:
                Volatile.Write(ref _intervalOpen, 0);
                _log.Debug($"Prompt {right.Prompt.Id} right in {right.ResponseMs} ms{(right.FirstTry ? "" : " after a miss")}" +
                    (right.LevelChange != 0 ? $", level {d.Level}" : ""));
                DrillPlayed.Text = "";
                DrillStaff.SetTint(CurrentColor);
                UpdateIntervals();
                EarStatus.Text = Strings.Get("Correct");
                EarStatus.Foreground = new SolidColorBrush(CurrentColor);
                var play = ++_earPlay;
                AfterDrill(EarRightMs, () =>
                {
                    if (play == _earPlay && _intervals == d)
                    {
                        NextInterval();
                    }
                });
                break;
        }
    }

    private void FinishIntervals()
    {
        if (_intervals is not { } d)
        {
            return;
        }

        var set = d.Record(DateTimeOffset.Now);
        EndIntervals();
        _log.Info($"Intervals and chords set finished: {set.RightFirstTry}/{set.Answered} right at the first try, {set.Replays} replays, level {set.StartLevel} to {set.EndLevel}");
        DrillSummary.Text = string.Join("\n", new[]
        {
            Strings.Format("RightFirstTry", set.RightFirstTry, set.Answered),
            Strings.Format(set.Replays == 1 ? "ReplayOne" : "ReplayMany", set.Replays),
            set.MedianMs is { } ms ? Strings.Format("MedianSeconds", ms / 1000.0) : "",
            LevelLine(set.StartLevel, set.EndLevel, DrillLevelName(IntervalLevels.Name(set.EndLevel))),
        }.Concat(set.MostMissed().Select(m => Strings.Format("MissedKind", KindLabel(m.Key), m.Value))).Where(l => l.Length > 0));
        if (_profile is { } p && IntervalHistory.IsValid(set))
        {
            // Closing waits for it (or asks), and until it is written it counts already: Again starts where it ended.
            var save = _pendingSaves.Add(new PendingIntervalSave(IntervalStoreOf(p), set));
            RefreshIntervalSets();
            _ = SaveIntervalSetAsync(p, save);
        }
    }

    private async Task SaveIntervalSetAsync(Profile p, PendingIntervalSave save)
    {
        var outcome = await save.TryAsync(Timeout.InfiniteTimeSpan);
        if (_closed)
        {
            return;
        }

        if (outcome == SaveOutcome.Saved && save.State is { } state && _profile?.Id == p.Id)
        {
            _intervalRead = state.Sets;
            _intervalLoaded = true;
            _intervalReadFailed = false;
            if (state.SetAsideAs is { } aside)
            {
                Show(InfoBarSeverity.Warning, Strings.Format("NSetsReadFailed", Strings.Get("IntervalsAndChords")), Strings.Format("NKeptAsNewSetList", aside, HistoryDir));
            }
        }
        else if (outcome != SaveOutcome.Saved)
        {
            Show(InfoBarSeverity.Error, _profile?.Id == p.Id ? Strings.Format("NSetNotSaved", Strings.Get("IntervalsAndChords")) : Strings.Format("NOwnerSetNotSaved", p.Name, Strings.Get("IntervalsAndChords")),
                save.Error ?? "");
        }

        RefreshIntervalSets();
    }

    /// <summary>Ends the set on screen: no prompt is open or sounding; the summary shows.</summary>
    private void EndIntervals()
    {
        _intervals = null;
        _earPlay++;
        Volatile.Write(ref _intervalOpen, 0);
        if (_earPlaying)
        {
            _earPlaying = false;
            _earPlayer?.Stop();
        }

        _ = DrillStaff.ShowAsync(null, RenderDrill);
        DrillStaff.Visibility = Visibility.Collapsed;
        DrillPlaying.Visibility = Visibility.Collapsed;
        DrillSummaryPanel.Visibility = Visibility.Visible;
        DrillTime.Value = 1;
        RefreshIntervalScreenRead();
    }

    private void StopIntervals(string reason)
    {
        if (_intervals is null)
        {
            return;
        }

        _log.Info($"Intervals and chords set stopped: {reason.Replace('\n', ' ')}; nothing kept");
        EndIntervals();
        DrillSummary.Text = reason;
    }

    /// <summary>Leaving the drill screen: an unfinished set is dropped, its prompt stopped, nothing of it kept.</summary>
    private void LeaveIntervals()
    {
        if (_intervals is null)
        {
            return;
        }

        _log.Info("Intervals and chords set left before its end; nothing kept");
        EndIntervals();
    }

    private void OnDrillReadRetry(object sender, RoutedEventArgs e) => OnIntervalsRetry(sender, e);

    /// <summary>
    /// The fake piano that answers Intervals and chords (test mode): it answers the set this profile starts next (same
    /// level and seed), each prompt only once it heard it on its MIDI in and the app waits for the answer. In the first
    /// prompt it plays a wrong key once, then every prompt right (the notes of a chord all down, then all up).
    /// </summary>
    private FakePianoScript FakeIntervalsScript()
    {
        var plan = new IntervalDrill(IntervalHistory.StartLevel(IntervalSets), new Random(DrillSeed ?? 1), IntervalPrompts);
        var steps = new List<FakeStep>();
        var waits = new List<(int Shown, IReadOnlyList<int> Heard)>();
        var time = 0L;
        while (plan.Next() is { } prompt)
        {
            plan.Listened(time);
            if (plan.Shown == 1)
            {
                var wrong = Enumerable.Range(prompt.Pitches.Min() + 1, 24).First(k => !prompt.Pitches.Contains(k));
                plan.Played(wrong, time);
                steps.Add(new(400, FakeStepKind.NoteOn, wrong, 70));
                waits.Add((plan.Shown, prompt.Pitches));
                plan.Released(wrong);
                steps.Add(new(120, FakeStepKind.NoteOff, wrong));
            }

            foreach (var pitch in prompt.Pitches)
            {
                plan.Played(pitch, time += 300);
                steps.Add(new(300, FakeStepKind.NoteOn, pitch, 80));
                waits.Add((plan.Shown, prompt.Pitches));
            }

            foreach (var pitch in prompt.Pitches)
            {
                plan.Released(pitch);
                steps.Add(new(150, FakeStepKind.NoteOff, pitch));
            }
        }

        var next = 0;
        async Task Gate(CancellationToken token)
        {
            var (shown, heard) = waits[Math.Min(next++, waits.Count - 1)];
            while (Volatile.Read(ref _intervalOpen) != shown || !Heard(heard))
            {
                await Task.Delay(15, token).ConfigureAwait(false);
            }
        }

        // The prompt's notes are the last ones the app sent to this piano.
        bool Heard(IReadOnlyList<int> pitches)
        {
            var ons = (_input.ConnectedFakePiano?.Received ?? []).Where(m => m.Length >= 3 && (m[0] & 0xF0) == 0x90 && m[2] > 0).Select(m => (int)m[1]).ToList();
            return ons.Count >= pitches.Count && ons.Skip(ons.Count - pitches.Count).SequenceEqual(pitches);
        }

        return new FakePianoScript(steps, Gate: Gate);
    }

    /// <summary>"Minor 6th, down" (an interval kind's English label) in the app language; an unknown label stays as it is.</summary>
    private static string KindLabel(string label)
    {
        var parts = label.Split(", ");
        if (parts.Length != 2)
        {
            return label;
        }

        var item = "Interval" + string.Concat(parts[0].Where(char.IsLetterOrDigit));
        var direction = "Dir" + char.ToUpperInvariant(parts[1][0]) + parts[1][1..];
        return Strings.Table.ContainsKey(item) && Strings.Table.ContainsKey(direction)
            ? Strings.Format("IntervalKind", Strings.Get(item), Strings.Get(direction))
            : label;
    }
}
