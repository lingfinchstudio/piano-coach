using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using PianoCoach.Practice;

namespace PianoCoach.App;

/// <summary>
/// The practice toolbar (docs/ux.md Practice screen): the hands, tempo and section popovers, which never pause the
/// practice, and ⋯ with zoom, the legend, More settings (which pause), the score tools and End. A change follows the
/// "When changes apply" table (<see cref="ChangeTiming"/>): what waits is named in the status line.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>When the settings changed during the practice in progress apply, or null when none wait.</summary>
    private ChangeApplies? _pending;

    /// <summary>When a metronome change applies (R14.7); it needs no new session, as its clicks are planned at a start.</summary>
    private ChangeApplies? _metronomeApplies;

    /// <summary>What ⋯ opens once it has closed: More settings, the score tools or End.</summary>
    private Action? _afterView;

    private bool _syncingToolbar;
    private bool _focusMetronome;

    /// <summary>The kind of practice in progress, for <see cref="ChangeTiming.When"/>.</summary>
    private RunKind CurrentRun =>
        _ladder is { Finished: false } ? RunKind.Ladder
        : _tempo is { Finished: false } ? RunKind.Tempo
        : _session is { Finished: false } s ? (s.ChunkSteps is not null ? RunKind.Chunks : s.HandStages is not null ? RunKind.HandsInTurn : RunKind.Wait)
        : RunKind.None;

    /// <summary>The practice in progress has begun: a pass started or ended, or a ladder pass was played.</summary>
    private bool RunBegun =>
        _ladder is { Finished: false } ladder ? ladder.Passes > 0 || _tempo is { Started: true }
        : _session is { Finished: false } s ? s.PassStarted || s.Pass > 1
        : _tempo is { Started: true, Finished: false };

    /// <summary>Any practice popover, menu or More settings is open: the practice shortcuts wait.</summary>
    private bool PracticePopoverOpen =>
        SettingsFlyout.IsOpen || PracticeMoreMenu.IsOpen || ViewFlyout.IsOpen || HandsFlyout.IsOpen || TempoFlyout.IsOpen || SectionFlyout.IsOpen;

    /// <summary>The setting a settings control changes.</summary>
    private PracticeSetting SettingOf(object sender)
    {
        if (ReferenceEquals(sender, GoalBox))
        {
            return PracticeSetting.Goal;
        }

        if (ReferenceEquals(sender, TempoBox))
        {
            return PracticeSetting.Tempo;
        }

        if (ReferenceEquals(sender, ModeBox))
        {
            return PracticeSetting.Mode;
        }

        if (ReferenceEquals(sender, ChunksCheck) || ReferenceEquals(sender, HandsInTurnCheck) || ReferenceEquals(sender, LadderCheck))
        {
            return PracticeSetting.PractiseKind;
        }

        if (ReferenceEquals(sender, SectionCheck) || ReferenceEquals(sender, FromBox) || ReferenceEquals(sender, ToBox) || ReferenceEquals(sender, FromPassBox))
        {
            return PracticeSetting.Section;
        }

        return PracticeSetting.Hands;
    }

    /// <summary>"Applies next pass" or "Applies at next start" while a change waits, otherwise empty.</summary>
    private string PendingText()
    {
        var shown = _metronomeApplies is { } m ? ChangeTiming.Later(_pending, m) : _pending;
        return shown switch
        {
            ChangeApplies.NextPass => Strings.Get("AppliesNextPass"),
            ChangeApplies.NextStart => Strings.Get("AppliesNextStart"),
            _ => "",
        };
    }

    /// <summary>The toolbar's hands, tempo and section, the waiting change and the legend.</summary>
    private void RefreshToolbar()
    {
        _syncingToolbar = true;
        try
        {
            // R13.2: while hands in turn is on, the hands read "In turn" and cannot change; the choice is kept.
            var inTurn = HandsInTurnOn;
            var hands = inTurn ? Strings.Get("InTurn") : HandsShort(HandsBox.SelectedIndex);
            HandsButtonText.Text = hands;
            AutomationProperties.SetName(HandsButton, Strings.Format("ToolbarHands", hands));
            HandsButton.IsEnabled = !inTurn && !_selection.Loading;
            SetChecked(HandsBothItem, HandsBox.SelectedIndex is not (1 or 2));
            SetChecked(HandsRightItem, HandsBox.SelectedIndex == 1);
            SetChecked(HandsLeftItem, HandsBox.SelectedIndex == 2);

            var percent = TempoPercentSetting;
            TempoSlider.Value = percent;
            TempoButtonText.Text = Strings.Format("ToolbarPercent", percent);
            AutomationProperties.SetName(TempoButton, RhythmOn ? Strings.Format("RhythmPercent", $"{percent}%") : Strings.Format("ToolbarTempo", TempoButtonText.Text));

            var section = SectionCheck.IsChecked == true && !double.IsNaN(FromBox.Value) && !double.IsNaN(ToBox.Value);
            SectionButtonText.Text = section ? Strings.Format("ToolbarSectionRange", (int)FromBox.Value, (int)ToBox.Value) : Strings.Get("WholePiece");
            var sectionName = section ? Strings.Format("MeasureRange", (int)FromBox.Value, (int)ToBox.Value) : Strings.Get("WholePiece");
            AutomationProperties.SetName(SectionButton, Strings.Format("ToolbarSection", sectionName));

            var pending = PendingText();
            foreach (var note in new[] { PendingStatus, PendingNote, HandsPending, TempoPending, SectionPending })
            {
                note.Text = pending;
                note.Visibility = Shown(pending.Length > 0);
            }

            ScoreLegend.Visibility = Shown(LegendSwitch.IsOn && _score is not null);
            LegendTiming.Visibility = Shown(TempoMode); // early or late is graded in tempo mode only
        }
        finally
        {
            _syncingToolbar = false;
        }

        static void SetChecked(RadioButton item, bool on)
        {
            if (item.IsChecked != on)
            {
                item.IsChecked = on;
            }
        }
    }

    private static string HandsShort(int index) => index switch { 1 => Strings.Get("RightShort"), 2 => Strings.Get("LeftShort"), _ => Strings.Get("BothShort") };

    /// <summary>Closes every practice popover and menu (leaving the screen, or a performance taking it over).</summary>
    private void HidePracticePopovers()
    {
        _afterView = null;
        SettingsFlyout.Hide();
        PracticeMoreMenu.Hide();
        ViewFlyout.Hide();
        HandsFlyout.Hide();
        TempoFlyout.Hide();
        SectionFlyout.Hide();
    }

    // ---- Hands ----

    private void OnToolbarHands(object sender, RoutedEventArgs e)
    {
        if (_syncingToolbar)
        {
            return;
        }

        var index = ReferenceEquals(sender, HandsRightItem) ? 1 : ReferenceEquals(sender, HandsLeftItem) ? 2 : 0;
        if (HandsBox.SelectedIndex != index)
        {
            HandsBox.SelectedIndex = index; // the settings change as from More: saved for the piece, applied by the table
        }
    }

    // ---- Tempo ----

    /// <summary>The marked tempo of the piece in beats per minute.</summary>
    private double MarkedBpm => _score?.Timeline.Tempo ?? TempoSession.DefaultMarkedBpm;

    private void OnTempoOpening(object sender, object e) => SyncTempoPopover();

    /// <summary>The slider and the beats per minute follow the tempo percent.</summary>
    private void SyncTempoPopover()
    {
        _syncingToolbar = true;
        try
        {
            TempoSlider.Value = TempoPercentSetting;
            TempoBpmBox.Value = Math.Round(MarkedBpm * TempoPercentSetting / 100);
        }
        finally
        {
            _syncingToolbar = false;
        }
    }

    private void OnTempoPreset(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var percent))
        {
            TempoBox.Value = percent;
            SyncTempoPopover();
        }
    }

    /// <summary>The slider sets the percent of the marked tempo (50–120 %).</summary>
    private void OnTempoSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncingToolbar || TempoBox is null || TempoFlyout is null || !TempoFlyout.IsOpen)
        {
            return; // set by SyncTempoPopover, or still loading
        }

        var percent = (int)Math.Round(e.NewValue);
        if (percent != TempoPercentSetting)
        {
            TempoBox.Value = percent;
        }

        SyncTempoPopover();
    }
    /// <summary>A tempo in beats per minute sets the percent of the marked tempo (within 50–120 %).</summary>
    private void OnTempoBpmChanged(NumberBox sender, NumberBoxValueChangedEventArgs e)
    {
        if (_syncingToolbar || double.IsNaN(e.NewValue) || MarkedBpm <= 0)
        {
            return;
        }

        var percent = Math.Clamp((int)Math.Round(e.NewValue * 100 / MarkedBpm), (int)TempoBox.Minimum, (int)TempoBox.Maximum);
        if (percent != TempoPercentSetting)
        {
            TempoBox.Value = percent;
        }

        SyncTempoPopover();
    }

    // ---- Section ----

    private void OnSectionOpening(object sender, object e)
    {
        _syncingToolbar = true;
        try
        {
            var on = SectionCheck.IsChecked == true && !double.IsNaN(FromBox.Value) && !double.IsNaN(ToBox.Value);
            SectionFromBox.Minimum = SectionToBox.Minimum = FromBox.Minimum;
            SectionFromBox.Maximum = SectionToBox.Maximum = ToBox.Maximum;
            SectionFromBox.Value = on ? FromBox.Value : FromBox.Minimum;
            SectionToBox.Value = on ? ToBox.Value : ToBox.Maximum;
            SectionPassBox.Maximum = FromPassBox.Maximum;
            SectionPassBox.Value = on && !double.IsNaN(FromPassBox.Value) ? FromPassBox.Value : 1;
            SectionPassBox.Visibility = Shown(_fromPassNeeded);
            SectionWholeButton.IsEnabled = on;
        }
        finally
        {
            _syncingToolbar = false;
        }
    }

    private void OnSectionWhole(object sender, RoutedEventArgs e)
    {
        if (SectionCheck.IsChecked == true)
        {
            SectionCheck.IsChecked = false;
            OnSettingsChanged(SectionCheck, e);
        }

        OnSectionOpening(sender, e);
    }

    /// <summary>A measure range (and its start's time through, R8.10) from the popover; the other end follows so that the range stays valid.</summary>
    private void OnSectionRangeChanged(NumberBox sender, NumberBoxValueChangedEventArgs e)
    {
        if (_syncingToolbar || double.IsNaN(SectionFromBox.Value) || double.IsNaN(SectionToBox.Value))
        {
            return;
        }

        var from = (int)SectionFromBox.Value;
        var to = (int)SectionToBox.Value;
        var pass = ReferenceEquals(sender, SectionFromBox) || double.IsNaN(SectionPassBox.Value) ? 1 : (int)SectionPassBox.Value; // a new start measure starts on its first time
        if (from > to)
        {
            (from, to) = ReferenceEquals(sender, SectionFromBox) ? (from, from) : (to, to);
        }

        _batchSettings = true;
        try
        {
            SectionCheck.IsChecked = true;
            FromPassBox.Value = Math.Clamp(pass, 1, (int)FromPassBox.Maximum);
            FromBox.Value = from;
            ToBox.Value = to;
        }
        finally
        {
            _batchSettings = false;
        }

        OnSettingsChanged(SectionCheck, e);
        OnSectionOpening(sender, e);
    }

    // ---- Restart now, ⋯ and More ----

    /// <summary>Every popover offers Restart now (D10): it starts again with the new settings.</summary>
    private void OnPopoverRestart(object sender, RoutedEventArgs e)
    {
        HandsFlyout.Hide();
        TempoFlyout.Hide();
        SectionFlyout.Hide();
        OnRestart(sender, e);
    }

    private void OnViewFlyoutClosed(object sender, object e)
    {
        var after = _afterView;
        _afterView = null;
        after?.Invoke();
    }

    private void CloseViewThen(Action after)
    {
        _afterView = after;
        ViewFlyout.Hide();
    }

    private void OnLegendToggled(object sender, RoutedEventArgs e) => RefreshToolbar();

    /// <summary>More settings: opening them pauses the practice (OnSettingsOpened).</summary>
    private void OnMoreSettings(object sender, RoutedEventArgs e) => CloseViewThen(() => SettingsFlyout.ShowAt(ViewMore));

    private void OnScoreTools(object sender, RoutedEventArgs e) => CloseViewThen(() => PracticeMoreMenu.ShowAt(ViewMore));

    private void OnPracticeEnd(object sender, RoutedEventArgs e) => CloseViewThen(GoBack);

    /// <summary>M: More settings with the metronome focused (R14; the change applies at the next start).</summary>
    private void OpenMetronome()
    {
        _focusMetronome = true;
        SettingsFlyout.ShowAt(ViewMore);
    }

    /// <summary>Focuses the metronome once More settings have opened from M.</summary>
    private void FocusMetronomeIfAsked()
    {
        if (_focusMetronome)
        {
            _focusMetronome = false;
            MetronomeCheck.Focus(FocusState.Keyboard);
        }
    }
}
