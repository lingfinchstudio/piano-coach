using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PianoCoach.Input;
using PianoCoach.Practice;
using PianoCoach.Score;
using Windows.System;

namespace PianoCoach.App;

/// <summary>
/// The focused practice screen (docs/ux.md Practice): the settings summary chip and its flyout (opening it pauses), the
/// transport bar, the report shown when a practice finishes, the keyboard that folds away while a piano is connected,
/// and the keyboard shortcuts.
/// </summary>
public sealed partial class MainWindow
{
    private bool _reportDismissed;
    private bool _settingsOpen;
    private bool _pausedForSettings;
    private bool _settingsClosing;
    private bool _batchSettings;
    private bool _keyboardForPiano;
    private bool _pausedForLoss;
    private bool _pendingSetup;

    private void InitPracticeScreen()
    {
        Root.PreviewKeyDown += OnShortcut;
        // The key-up of a shortcut key must not also click the focused button (Space on a focused Demo button).
        Root.PreviewKeyUp += (_, e) =>
        {
            if (_shortcutKey == e.Key)
            {
                _shortcutKey = null;
                e.Handled = true;
            }
        };
    }

    private VirtualKey? _shortcutKey;

    private void SetImportEnabled(bool on) => ImportItem.IsEnabled = OmrImportItem.IsEnabled = SettingsImport.IsEnabled = SettingsOmrImport.IsEnabled = on;

    private void SetDemoLabel(string text, bool stop)
    {
        DemoText.Text = text;
        DemoIcon.Glyph = stop ? "\uE71A" : "\uE767";
        AutomationProperties.SetName(DemoButton, text);
    }

    /// <summary>"Right hand · m. 5–12 · Tempo 75%" (or Chinese): the practice settings in one line (the chip, Home).</summary>
    private string SetupText()
    {
        var section = SectionCheck.IsChecked == true && !double.IsNaN(FromBox.Value) && !double.IsNaN(ToBox.Value)
            ? Strings.Format("MeasureRange", (int)FromBox.Value, (int)ToBox.Value) : Strings.Get("WholePiece");
        var percent = $"{(double.IsNaN(TempoBox.Value) ? 100 : TempoBox.Value):0}%";
        var mode = RhythmOn ? Strings.Format("RhythmPercent", percent) : ModeBox.SelectedIndex == 1 ? Strings.Format("TempoPercentMode", percent) : Strings.Get("Wait");
        return $"{(HandsInTurnOn ? Strings.Get("HandsInTurn") : HandsName(HandsBox.SelectedIndex))} · {section} · {mode}";
    }

    private bool PracticeRunning => !_demo.Active && !PracticePaused && (_session is { Finished: false } || _tempo is { Started: true, Finished: false });

    private void RefreshPracticeChrome()
    {
        PracticeChipText.Text = SetupText();
        PendingNote.Visibility = Shown(_pendingSetup);
        AutomationProperties.SetName(PracticeChip, Strings.Format("PracticeSettingsName", PracticeChipText.Text));
        var start = _tempo is { Started: false };
        StartButton.Visibility = Shown(start);
        PauseButton.Visibility = Shown(!start);
        var paused = PracticePaused;
        PauseIcon.Glyph = paused ? "\uE768" : "\uE769";
        AutomationProperties.SetName(PauseButton, paused ? Strings.Get("Resume") : Strings.Get("Pause"));
        ToolTipService.SetToolTip(PauseButton, paused ? Strings.Get("ResumeTip") : Strings.Get("PauseTip"));
        var finished = _session?.Finished == true || (_tempo?.Finished == true && _ladder is null or { Finished: true });
        ReportOverlay.Visibility = Shown(finished && !_reportDismissed && !_demo.Active);
        RefreshReportTake(finished);
        RefreshRhythm(finished);
        if (finished)
        {
            ReportTitle.Text = _perf?.Sight is { } excerpt ? Reports.SightTitle(excerpt.Level)
                : _perf is not null ? Strings.Get("Performance")
                : _ladder is not null ? Strings.Get("LadderFinished")
                : _tempo is not null ? (_rhythmRun ? Strings.Get("RhythmRunFinished") : Strings.Get("RunComplete"))
                : Strings.Get("PracticeComplete");
            var (hotspots, section) = _perf?.Sight is null ? ReportHotspotsAndSection() : ([], null); // an excerpt has no measures to practise
            ReportHotspotList.Text = HotspotText(hotspots);
            ReportHotspots.Visibility = Shown(hotspots.Count > 0);
            ReportMeasures.Visibility = Shown(section is not null);
            TintHotspots(hotspots);
        }

        RefreshPerformance();
    }

    // ---- Mistake hotspots (R10) ----

    private (object Report, IReadOnlyList<MeasureMistakes> Hotspots, (Hands Hands, Section Section)? Section)? _reportHotspots;
    private List<string> _tinted = [];

    /// <summary>The finished session's hotspots and the section of Practise these measures for its hands, worked out once per report.</summary>
    private (IReadOnlyList<MeasureMistakes> Hotspots, (Hands Hands, Section Section)? Section) ReportHotspotsAndSection()
    {
        object owner = (object?)_session ?? _tempo!;
        if (_reportHotspots is not { } r || !ReferenceEquals(r.Report, owner))
        {
            var errors = _ladder is not null ? _ladderPasses.SelectMany(p => p.MeasureErrors) // R11.9: summed over the passes
                : _tempo is not null && _rhythmRun ? [] // P6: extra taps are not mistakes in the piece's notes
                : _session?.Report(Now).MeasureErrors ?? _tempo?.Report(Now).MeasureErrors ?? [];
            var hotspots = HotspotsOf(MistakeHotspots.Of(errors));
            r = (owner, hotspots, HotspotSection(hotspots, ReportedHands));
            _reportHotspots = r;
        }

        return (r.Hotspots, r.Section);
    }

    /// <summary>R10.4–5: the hotspots among the piece's measures (both hands).</summary>
    private IReadOnlyList<MeasureMistakes> HotspotsOf(IEnumerable<MeasureMistakes> counts) =>
        _score is null ? [] : MistakeHotspots.Hotspots(counts, _score.Timeline.ExpectedEvents(Hands.Both).Select(e => e.Measure));

    /// <summary>The hands of the reported session, not a change still pending for the next pass.</summary>
    private Hands ReportedHands => _setup?.Hands switch { "Right" => Hands.Right, "Left" => Hands.Left, null => SelectedHands, _ => Hands.Both };

    /// <summary>R10.7: the hands (<paramref name="hands"/>, or both when a hotspot has none of their notes) and section.</summary>
    private (Hands Hands, Section Section)? HotspotSection(IReadOnlyList<MeasureMistakes> hotspots, Hands hands)
    {
        if (_score is null || hotspots.Count == 0)
        {
            return null;
        }

        List<PracticeEvent> events = [.. _score.Timeline.ExpectedEvents(hands).Select(ToPractice)];
        if (hands != Hands.Both && MistakeHotspots.NeedsBothHands(hotspots, events))
        {
            hands = Hands.Both;
            events = [.. _score.Timeline.ExpectedEvents(hands).Select(ToPractice)];
        }

        return MistakeHotspots.Section(hotspots, events) is { } s ? (hands, s) : null;
    }

    /// <summary>R10.6: "m. 7 · 3", one line per hotspot in rank order.</summary>
    internal static string HotspotText(IEnumerable<MeasureMistakes> hotspots) =>
        string.Join("\n", hotspots.Select(m => Strings.Format("HotspotLine", m.Measure, m.Count)));

    /// <summary>R10.6: tints every occurrence of the hotspot measures; empty clears the tint.</summary>
    private void TintHotspots(IReadOnlyList<MeasureMistakes> hotspots)
    {
        var measures = hotspots.Select(h => h.Measure).ToHashSet();
        List<string> notes = _score is null || measures.Count == 0 ? []
            : [.. _score.Timeline.ExpectedEvents(Hands.Both).Where(e => measures.Contains(e.Measure)).SelectMany(e => e.NoteIds)];
        if (!notes.SequenceEqual(_tinted))
        {
            _tinted = notes;
            Score.SetTint(notes);
        }
    }

    /// <summary>R10.8: practises <paramref name="hotspots"/> with the current hands, mode, tempo and other settings.</summary>
    private bool PractiseHotspots((Hands Hands, Section Section)? section)
    {
        if (section is not { } s)
        {
            return false;
        }

        SetSection(s.Section.From, s.Section.To, s.Hands);
        return true;
    }

    /// <summary>记录: the current piece's hotspots over all of this profile's saved sessions on it (R10.3).</summary>
    private void RefreshRecordsHotspots()
    {
        var entry = _selection.CurrentKey as ScoreEntry;
        var hotspots = entry is null ? [] : HotspotsOf(MistakeHotspots.Cumulative(_entries, ScoreIdOf(entry)));
        RecordsHotspotTitle.Text = Strings.Format("MostMistakesIn", entry?.Title);
        RecordsHotspotList.Text = HotspotText(hotspots);
        RecordsHotspots.Visibility = Shown(hotspots.Count > 0);
        RecordsMeasures.Visibility = Shown(HotspotSection(hotspots, SelectedHands) is not null);
    }

    private void OnRecordsMeasures(object sender, RoutedEventArgs e)
    {
        if (_selection.CurrentKey is ScoreEntry entry
            && PractiseHotspots(HotspotSection(HotspotsOf(MistakeHotspots.Cumulative(_entries, ScoreIdOf(entry))), SelectedHands)))
        {
            OpenPractice();
        }
    }

    // ---- Settings chip ----

    private void OnSettingsOpened(object sender, object e)
    {
        if (_settingsClosing)
        {
            return; // closed again before it had finished opening
        }

        _settingsOpen = true;
        HoldForSettings();
    }

    /// <summary>While the settings are open, the practice is paused; closing them resumes it.</summary>
    private void HoldForSettings()
    {
        if (_settingsOpen && PracticeRunning)
        {
            PausePractice("settings opened");
            PauseButton.IsChecked = true;
            _pausedForSettings = true;
            Refresh();
        }
    }

    /// <summary>
    /// The practice resumes as soon as the settings start to close (Done, Esc or a click outside), not once the closing
    /// transition has ended: notes played straight after Done are matched (W37).
    /// </summary>
    private void OnSettingsClosing(FlyoutBase sender, FlyoutBaseClosingEventArgs e)
    {
        if (e.Cancel)
        {
            return;
        }

        _settingsClosing = true;
        _settingsOpen = false;
        if (!_pausedForSettings)
        {
            return;
        }

        _pausedForSettings = false;
        if (HasPractice && PracticePaused)
        {
            if (_demo.Active)
            {
                _pausedForDemo = true;
            }
            else
            {
                ResumePractice("settings closed");
                PauseButton.IsChecked = false;
            }
        }

        Refresh();
    }

    private void OnSettingsDone(object sender, RoutedEventArgs e) => SettingsFlyout.Hide();

    // ---- Report ----

    /// <summary>Practises the measures with the most mistakes (R10), keeping the hands, mode and tempo.</summary>
    private void OnReportMeasures(object sender, RoutedEventArgs e)
    {
        var section = ReportHotspotsAndSection().Section;
        LeavePerformance(); // after a performance they are practised with the piece's own settings
        PractiseHotspots(section);
    }

    private void SetSection(int from, int to, Hands? hands = null)
    {
        _batchSettings = true;
        try
        {
            if (hands is { } h)
            {
                HandsBox.SelectedIndex = h switch { Hands.Right => 1, Hands.Left => 2, _ => 0 };
            }

            SectionCheck.IsChecked = true;
            FromPassBox.Value = 1;
            FromBox.Value = from;
            ToBox.Value = to;
        }
        finally
        {
            _batchSettings = false;
        }

        RememberPieceSettings(); // R10.8: Practise these measures keeps its section and hands for the piece
        NewSession();
    }

    // ---- Keyboard and piano ----

    private void OnKeyboardToggle(object sender, RoutedEventArgs e) => KeyboardPanel.Visibility = Shown(KeyboardToggle.IsChecked == true);

    private void OnDrillKeyboardToggle(object sender, RoutedEventArgs e) => DrillKeyboard.Visibility = Shown(DrillKeyboardToggle.IsChecked == true);

    /// <summary>The on-screen keyboard folds away when a piano connects and comes back when it disconnects; the user can toggle it.</summary>
    private void SyncKeyboardToPiano()
    {
        var piano = _connectedDevice is { Kind: not MidiDeviceKind.ComputerKeyboard };
        PracticeDot.Fill = DeviceDot.Fill;
        AutomationProperties.SetName(PracticeDot, _connectedDevice is { } d ? Strings.Format("PianoName", d) : Strings.Get("PianoNotConnected"));
        if (piano == _keyboardForPiano)
        {
            return;
        }

        _keyboardForPiano = piano;
        KeyboardToggle.IsChecked = DrillKeyboardToggle.IsChecked = !piano;
        KeyboardPanel.Visibility = DrillKeyboard.Visibility = Shown(!piano);
        if (piano && _pausedForLoss)
        {
            _pausedForLoss = false;
            if (HasPractice && PracticePaused && !_demo.Active)
            {
                ResumePractice("piano reconnected");
                PauseButton.IsChecked = false;
                Refresh();
            }
        }
    }

    /// <summary>
    /// The piano was lost (ST-6): pause the practice where it is (resumed when a piano connects again) and offer to reconnect
    /// that piano or to go on with the on-screen keyboard.
    /// </summary>
    /// <param name="lostAt">When the link reported the loss (<see cref="System.Diagnostics.Stopwatch"/> ticks): ST-6 pauses within 200 ms of it.</param>
    private void OnPianoLost(MidiDeviceEntry device, long lostAt)
    {
        if (_perf is { Stage: PerformStage.Running })
        {
            StopPerformance("piano lost", banner: true); // nothing pauses a performance
        }
        else if (PracticeRunning)
        {
            PausePractice("piano lost");
            PauseButton.IsChecked = true;
            _pausedForLoss = true;
            Refresh();
            _log.Info($"Practice paused {System.Diagnostics.Stopwatch.GetElapsedTime(lostAt).TotalMilliseconds:0} ms after the piano was lost");
        }

        var reconnect = new Button { Content = Strings.Get("Reconnect") };
        AutomationProperties.SetAutomationId(reconnect, "NoticeReconnect");
        reconnect.Click += (_, _) =>
        {
            if (DeviceBox.Items.FirstOrDefault(i => Equals(i, device)) is { } item)
            {
                DeviceBox.SelectedItem = item;
                OnConnect(reconnect, new RoutedEventArgs());
            }
            else
            {
                ShowScreen(Screen.Settings);
            }

            Notice.IsOpen = false;
        };
        Notice.ActionButton = reconnect;
        var onScreen = new Button { Content = Strings.Get("ContinueOnScreenKeyboard") };
        AutomationProperties.SetAutomationId(onScreen, "NoticeKeyboard");
        onScreen.Click += (_, _) =>
        {
            Notice.IsOpen = false;
            KeyboardToggle.IsChecked = DrillKeyboardToggle.IsChecked = true;
            KeyboardPanel.Visibility = DrillKeyboard.Visibility = Visibility.Visible;
            if (_pausedForLoss)
            {
                _pausedForLoss = false;
                if (HasPractice && PracticePaused && !_demo.Active)
                {
                    ResumePractice("on-screen keyboard after the piano was lost");
                    PauseButton.IsChecked = false;
                    Refresh();
                }
            }
        };
        Notice.Content = onScreen;
    }

    // ---- Shortcuts ----

    /// <summary>
    /// docs/ux.md shortcuts on the practice screen: Space play/pause, R restart, D demo, H hands, [ and ] the section at
    /// the current measure, Esc back. Not while typing, in a flyout, in the quick fix, or (letters) while the computer
    /// keyboard is the piano.
    /// </summary>
    private void OnShortcut(object sender, KeyRoutedEventArgs e)
    {
        if (!e.Handled && _screen == Screen.Drill && e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            GoBack(); // the note reading drill: Esc leaves it, keeping nothing of an unfinished set
            return;
        }

        if (e.Handled || _screen != Screen.Practice || _quickFix is not null || SettingsFlyout.IsOpen || PracticeMoreMenu.IsOpen
            || ViewFlyout.IsOpen || PickerPanel.Visibility == Visibility.Visible || Held(VirtualKey.Control) || Held(VirtualKey.Menu))
        {
            return;
        }

        var focused = FocusManager.GetFocusedElement(Root.XamlRoot);
        if (focused is TextBox or PasswordBox or RichEditBox or ComboBox or NumberBox)
        {
            return;
        }

        // With the computer keyboard connected, letters (also those an input method reports as ProcessKey) are notes.
        var letter = e.Key is >= VirtualKey.A and <= VirtualKey.Z or ProcessKey;
        if (letter && _input.ConnectedKeyboard is not null)
        {
            return;
        }

        // A held key repeats: it must not toggle the demo or the pause on and off, or restart again and again.
        if (e.KeyStatus.WasKeyDown && e.Key is VirtualKey.Space or VirtualKey.R or VirtualKey.D)
        {
            e.Handled = true;
            return;
        }

        if (_perf is not null)
        {
            // A performance has no pause, restart, demo or settings: Esc asks to end one under way, else goes back.
            e.Handled = e.Key == VirtualKey.Escape
                && (_perf.Stage == PerformStage.Running ? Run(PerformEnd, () => OnPerformEnd(this, new RoutedEventArgs())) : Run(PracticeBack, GoBack));
            if (e.Handled)
            {
                _shortcutKey = e.Key;
            }

            return;
        }

        e.Handled = e.Key switch
        {
            VirtualKey.Space => TogglePlay(),
            VirtualKey.R => Run(RestartButton, () => OnRestart(this, new RoutedEventArgs())),
            VirtualKey.D => Run(DemoButton, () => OnDemo(DemoKey, new RoutedEventArgs())),
            VirtualKey.H => !HandsInTurnOn && Run(HandsBox, () => HandsBox.SelectedIndex = (HandsBox.SelectedIndex + 1) % 3),
            (VirtualKey)219 => SectionEdge(start: true),
            (VirtualKey)221 => SectionEdge(start: false),
            VirtualKey.Escape => Run(PracticeBack, GoBack),
            _ => false,
        };
        if (e.Handled)
        {
            _shortcutKey = e.Key;
        }

        static bool Held(VirtualKey k) =>
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
    }

    private static bool Run(Control control, Action action)
    {
        if (!control.IsEnabled)
        {
            return false;
        }

        action();
        return true;
    }

    private bool TogglePlay()
    {
        if (StartButton.Visibility == Visibility.Visible)
        {
            return Run(StartButton, () => OnStart(this, new RoutedEventArgs()));
        }

        if (!HasPractice || !PauseButton.IsEnabled)
        {
            return false;
        }

        PauseButton.IsChecked = !PracticePaused;
        OnPause(this, new RoutedEventArgs());
        return true;
    }

    /// <summary>[ starts the section at the current measure, ] ends it there; the other end is kept when it still fits.</summary>
    private bool SectionEdge(bool start)
    {
        var current = _session is { Finished: false } s ? s.CurrentEvent
            : _tempo is { Finished: false, NextEvent: >= 0 and var next } t ? t.Events[next] : null;
        if (current is null || _drawn.Count == 0 || !SectionCheck.IsEnabled)
        {
            return false;
        }

        var m = current.Measure;
        var on = SectionCheck.IsChecked == true && !double.IsNaN(FromBox.Value) && !double.IsNaN(ToBox.Value);
        var from = on ? (int)FromBox.Value : _drawn.Keys.Min(p => p.Measure);
        var to = on ? (int)ToBox.Value : _drawn.Keys.Max(p => p.Measure);
        if (start)
        {
            from = m;
            to = Math.Max(to, m);
        }
        else
        {
            to = m;
            from = Math.Min(from, m);
        }

        SetSection(from, to);
        return true;
    }
}
