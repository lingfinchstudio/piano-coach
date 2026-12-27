using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using PianoCoach.Practice;
using PianoCoach.Score;

namespace PianoCoach.App;

/// <summary>
/// The section on the score (docs/ux.md Section, UX-2): tap, drag, shift-tap and the A/B handles on the practice score
/// and the piece page's preview pick a section in performance order (R8.10); a chip names it and × goes back to the
/// whole piece. Both edit the same settings as the toolbar's Section popover, saved per piece, and a change applies as
/// "When changes apply" says (<see cref="ChangeTiming"/>).
/// </summary>
public sealed partial class MainWindow
{
    private SectionPicker? _sectionPicker;
    private SectionGesture? _sectionGesture;
    private SectionTaps? _sectionTaps;
    private IReadOnlyList<string> _measureIds = [];
    private readonly Dictionary<string, int> _measureIndexOf = [];
    // The view a gesture in progress started on: the other view's events are ignored until it ends.
    private ScoreSectionOverlay? _gestureOn;

    private void InitSectionOnScore()
    {
        foreach (var overlay in new[] { Score.Section, DetailPreview.Section })
        {
            overlay.Pressed += press => OnScorePressed(overlay, press);
            overlay.Tapped += OnScoreTapped;
            overlay.Moved += id => OnScoreMoved(overlay, id);
            overlay.Released += () => OnScoreReleased(overlay);
            overlay.Cancelled += () => OnScoreCancelled(overlay);
            overlay.MenuRequested += (id, at) => OnScoreMeasureMenu(overlay, id, at);
        }

        Score.MeasureName = id => _measureIndexOf.TryGetValue(id, out var index) && _sectionPicker?.PlaysOf(index) is [var first, ..]
            ? first.Measure.ToString(CultureInfo.InvariantCulture) : null;
        // A click near a note offers its finger only while fingering is shown (or picks it for a quick fix); elsewhere it
        // selects a section.
        Score.NotePicking = () => _quickFix is not null || (_fingering != FingeringDisplay.Off && _screen == Screen.Practice);
    }

    /// <summary>A newly loaded score: its played measures in performance order and its drawn measures.</summary>
    private void UseSectionPicker(ScoreDocument score)
    {
        _sectionGesture?.Cancel();
        _sectionPicker = new SectionPicker(score.Timeline.PlayedMeasures());
        _sectionGesture = new SectionGesture(_sectionPicker);
        _sectionTaps = new SectionTaps(_sectionPicker);
        _measureIds = score.Timeline.MeasureIds;
        _measureIndexOf.Clear();
        for (var i = 0; i < _measureIds.Count; i++)
        {
            _measureIndexOf.TryAdd(_measureIds[i], i);
        }
    }

    /// <summary>The section on the score can change: a score is loaded, not loading another, and no quick fix is open.</summary>
    private bool SectionEditable => _sectionPicker is not null && _score is not null && !_selection.Loading && _quickFix is null;

    private ScoreSection? ChosenScoreSection() => ChosenSection() is { } s ? new ScoreSection(s.From, s.To, s.FromOccurrence) : null;

    /// <summary>"m. 9–12", "m. 5", "m. 5 (time 2)" (or Chinese), or the whole piece: the section's name in every place it is shown.</summary>
    internal static string SectionName(Section? section) => section switch
    {
        null => Strings.Get("WholePiece"),
        { From: var f, To: var t, FromOccurrence: > 1 and var o } when f == t => Strings.Format("MeasureOneTime", f, o),
        { From: var f, To: var t, FromOccurrence: > 1 and var o } => Strings.Format("MeasureRangeTime", f, t, o),
        { From: var f, To: var t } when f == t => Strings.Format("MeasureOne", f),
        { From: var f, To: var t } => Strings.Format("MeasureRange", f, t),
    };

    private void OnScorePressed(ScoreSectionOverlay overlay, SectionPress press)
    {
        if (!SectionEditable || _sectionGesture is not { } gesture || !_measureIndexOf.TryGetValue(press.MeasureId, out var index))
        {
            return;
        }

        _gestureOn = overlay;
        _sectionTaps?.Reset();
        gesture.Press(ChosenScoreSection(), index, press.Handle, press.Shift);
        ShowOnScore(gesture.Preview);
    }

    // A touch tap (a drag scrolls): tap A then tap B, or tap a handle then where it goes (SectionTaps).
    private void OnScoreTapped(SectionPress press)
    {
        if (!SectionEditable || _sectionGesture is { Active: true } || _sectionTaps is not { } taps
            || !_measureIndexOf.TryGetValue(press.MeasureId, out var index))
        {
            return;
        }

        ApplyScoreSection(taps.Tap(ChosenScoreSection(), index, press.Handle));
    }

    private void OnScoreMoved(ScoreSectionOverlay overlay, string id)
    {
        if (_gestureOn == overlay && _sectionGesture is { Active: true } gesture && _measureIndexOf.TryGetValue(id, out var index) && gesture.Move(index))
        {
            ShowOnScore(gesture.Preview);
        }
    }

    private void OnScoreReleased(ScoreSectionOverlay overlay)
    {
        if (_gestureOn != overlay || _sectionGesture is not { Active: true } gesture)
        {
            return;
        }

        _gestureOn = null;
        ApplyScoreSection(gesture.Release());
    }

    private void OnScoreCancelled(ScoreSectionOverlay overlay)
    {
        if (_gestureOn != overlay)
        {
            return;
        }

        _gestureOn = null;
        _sectionGesture?.Cancel();
        SyncSectionOnScore();
    }

    /// <summary>A measure's menu: in a score that plays it more than once, which time through the section starts on (R8.10).</summary>
    private void OnScoreMeasureMenu(ScoreSectionOverlay overlay, string id, Windows.Foundation.Point at)
    {
        if (!SectionEditable || _sectionPicker is not { } picker || !_measureIndexOf.TryGetValue(id, out var index)
            || picker.PlaysOf(index) is not { Count: > 1 } plays)
        {
            return;
        }

        var chosen = ChosenScoreSection();
        var menu = new MenuFlyout();
        foreach (var play in plays)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = Strings.Format("MeasureOneTime", play.Measure, play.Occurrence),
                IsChecked = chosen == new ScoreSection(play.Measure, play.Measure, play.Occurrence),
            };
            AutomationProperties.SetAutomationId(item, $"SectionTime{play.Occurrence}");
            var occurrence = play.Occurrence;
            item.Click += (_, _) => ApplyScoreSection(picker.Tap(index, occurrence));
            menu.Items.Add(item);
        }

        menu.ShowAt(overlay.Surface, new FlyoutShowOptions { Position = at });
    }

    /// <summary>A section picked on the score: the same settings the Section popover sets, applied when ChangeTiming says.</summary>
    private void ApplyScoreSection(ScoreSection? section)
    {
        if (section is null || !SectionEditable || section == ChosenScoreSection())
        {
            SyncSectionOnScore();
            return;
        }

        _batchSettings = true;
        try
        {
            SectionCheck.IsChecked = true;
            FromPassBox.Value = Math.Clamp(section.FromOccurrence, 1, (int)FromPassBox.Maximum);
            FromBox.Value = section.From;
            ToBox.Value = section.To;
        }
        finally
        {
            _batchSettings = false;
        }

        OnSettingsChanged(SectionCheck, new RoutedEventArgs());
        SyncSectionOnScore();
    }

    /// <summary>× on a section chip: the whole piece, as the popover's Whole piece.</summary>
    private void OnScoreSectionClear(object sender, RoutedEventArgs e)
    {
        if (SectionCheck.IsChecked == true)
        {
            SectionCheck.IsChecked = false;
            OnSettingsChanged(SectionCheck, e);
        }

        SyncSectionOnScore();
    }

    // Draws a section (a gesture's preview) on both views.
    private void ShowOnScore(ScoreSection? section)
    {
        var covered = section is not null && _sectionPicker?.Covered(section) is { } c ? c : ((IReadOnlyList<int>, int, int)?)null;
        var ids = covered?.Item1.Where(i => i < _measureIds.Count).Select(i => _measureIds[i]).ToList() ?? [];
        var start = covered is { Item2: var s } && s < _measureIds.Count ? _measureIds[s] : null;
        var end = covered is { Item3: var e } && e < _measureIds.Count ? _measureIds[e] : null;
        Score.Section.Show(ids, start, end);
        DetailPreview.Section.Show(ids, start, end);
    }

    /// <summary>Shows the chosen section on the score, the preview and their chips (called whenever the settings are shown).</summary>
    private void SyncSectionOnScore()
    {
        if (_sectionGesture is { Active: true })
        {
            return; // the gesture's preview stays until it ends
        }

        var chosen = ChosenSection();
        ShowOnScore(_score is null ? null : ChosenScoreSection());
        var name = SectionName(chosen);
        ScoreSectionText.Text = SectionChipText.Text = name;
        ScoreSectionChip.Visibility = SectionChip.Visibility = Shown(chosen is not null && _score is not null);
        ScoreSectionClear.IsEnabled = SectionChipClear.IsEnabled = !_selection.Loading;

        // What the next touch tap does, while it waits for one.
        var next = _sectionTaps?.Next(ChosenScoreSection()) ?? SectionTapNext.None;
        var hint = next switch
        {
            SectionTapNext.End => Strings.Get("SectionTapEnd"),
            SectionTapNext.MoveStart or SectionTapNext.MoveEnd => Strings.Get("SectionTapMove"),
            _ => null,
        };
        ScoreSectionHint.Text = SectionChipHint.Text = hint ?? "";
        ScoreSectionHint.Visibility = SectionChipHint.Visibility = Shown(hint is not null);
        var armed = next switch
        {
            SectionTapNext.MoveStart => SectionHandle.Start,
            SectionTapNext.MoveEnd => SectionHandle.End,
            _ => SectionHandle.None,
        };
        Score.Section.Armed = DetailPreview.Section.Armed = armed;
    }
}
