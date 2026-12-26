using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PianoCoach.Input;
using PianoCoach.Playback;
using PianoCoach.Score;
using Windows.System;
using Windows.UI;

namespace PianoCoach.App;

/// <summary>
/// Quick fix: corrects common OMR mistakes in an imported score without leaving the app. Edits go to the MusicXML
/// (<see cref="QuickFixEditor"/>), which is laid out again after each one; Save writes it back to the stored score.
/// </summary>
public sealed partial class MainWindow
{
    private static Color SelectedColor => ThemeTokens.Fixed("PcScoreAccentInkColor");
    private static Color FlaggedColor => ThemeTokens.Fixed("PcScoreTimingColor");

    private QuickFixEditor? _quickFix;
    private ScoreEntry? _quickFixEntry;
    private string? _quickFixOnDisk; // the stored MusicXML quick fix opened or last saved
    private string? _quickFixSelected;
    private IReadOnlyList<MeasureIssue> _quickFixIssues = [];
    private IDemoOutput? _quickFixSound;
    private int _quickFixRender;
    private int _quickFixSounding = -1;

    private async void OnQuickFix(object sender, RoutedEventArgs e)
    {
        if (SelectedImported is not { } entry || _loader is null || _quickFix is not null)
        {
            return;
        }

        try
        {
            var xml = await Task.Run(() => ScoreImport.MusicXml(File.ReadAllBytes(entry.Path)));
            _quickFix = new QuickFixEditor(xml);
            _quickFixOnDisk = xml;
        }
        catch (Exception ex) when (ex is ScoreImportException or FormatException or IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Show(InfoBarSeverity.Error, Strings.Get("NQuickFixCannotOpen"), ex.Message);
            return;
        }

        if (_demo.Active)
        {
            _demoStoppedBy = "quick fix";
            _demo.Stop();
        }

        _quickFixEntry = entry;
        _quickFixSelected = _quickFix.NoteIds is { Count: > 0 } all ? all[0] : null;
        QuickFixPanel.Visibility = Visibility.Visible;
        Score.PickNotes = true;
        Score.NoteClicked += OnQuickFixClicked;
        // Every note now has an id (added ones are saved with the fixes), so the drawn notes map back to the MusicXML.
        await RenderQuickFixAsync(play: false);
    }

    private void OnQuickFixClicked(object? sender, string id)
    {
        if (_quickFix?.Note(id) is not null)
        {
            Select(id, play: true);
        }
    }

    private void OnQuickFixUndo(object sender, RoutedEventArgs e) => QuickFixEdit(q => q.Undo());

    private void OnQuickFixRedo(object sender, RoutedEventArgs e) => QuickFixEdit(q => q.Redo());

    private void OnQuickFixSave(object sender, RoutedEventArgs e) => SaveQuickFix();

    private async void OnQuickFixDone(object sender, RoutedEventArgs e) => await EndQuickFixAsync();

    /// <summary>The keys of quick fix (see the panel's help line). Text boxes keep their keys.</summary>
    private void OnQuickFixKey(object sender, KeyRoutedEventArgs e)
    {
        if (_quickFix is null || FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox or PasswordBox or RichEditBox or NumberBox)
        {
            return;
        }

        static bool Held(VirtualKey k) =>
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var ctrl = Held(VirtualKey.Control);
        var shift = Held(VirtualKey.Shift);
        var id = _quickFixSelected;
        var handled = true;
        switch (e.Key)
        {
            case VirtualKey.Z when ctrl:
                QuickFixEdit(x => x.Undo());
                break;
            case VirtualKey.Y when ctrl:
                QuickFixEdit(x => x.Redo());
                break;
            case VirtualKey.S when ctrl:
                SaveQuickFix();
                break;
            case VirtualKey.Escape:
                _ = EndQuickFixAsync();
                break;
            case VirtualKey.Left or VirtualKey.Right when !ctrl:
                Move(e.Key == VirtualKey.Right ? 1 : -1);
                break;
            case VirtualKey.Up or VirtualKey.Down when id is not null && !ctrl:
                QuickFixEdit(x => x.Transpose(id, (e.Key == VirtualKey.Up ? 1 : -1) * (shift ? 12 : 1)));
                break;
            case (VirtualKey)187 or VirtualKey.Add when id is not null && !ctrl: // '=' / '+'
                QuickFixEdit(x => x.SetAccidental(id, QuickAccidental.Sharp));
                break;
            case (VirtualKey)189 or VirtualKey.Subtract when id is not null && !ctrl: // '-'
                QuickFixEdit(x => x.SetAccidental(id, QuickAccidental.Flat));
                break;
            case VirtualKey.N when id is not null && !ctrl:
                QuickFixEdit(x => x.SetAccidental(id, QuickAccidental.Natural));
                break;
            case >= VirtualKey.Number1 and <= VirtualKey.Number6 when id is not null && !ctrl && !shift:
                QuickFixEdit(x => x.SetDuration(id, e.Key - VirtualKey.Number1 + 1));
                break;
            case >= VirtualKey.NumberPad1 and <= VirtualKey.NumberPad6 when id is not null && !ctrl:
                QuickFixEdit(x => x.SetDuration(id, e.Key - VirtualKey.NumberPad1 + 1));
                break;
            case (VirtualKey)190 or VirtualKey.Decimal when id is not null && !ctrl: // '.'
                QuickFixEdit(x => x.ToggleDot(id));
                break;
            case VirtualKey.R when id is not null && !ctrl:
                QuickFixEdit(x => x.ToggleRest(id));
                break;
            case VirtualKey.Delete or VirtualKey.Back when id is not null:
                QuickFixEdit(x =>
                {
                    var next = x.Delete(id);
                    _quickFixSelected = next;
                    return true;
                });
                break;
            case VirtualKey.Insert when id is not null:
                QuickFixEdit(x =>
                {
                    _quickFixSelected = x.Insert(id);
                    return _quickFixSelected is not null;
                });
                break;
            default:
                handled = false;
                break;
        }

        e.Handled = handled;
    }

    private void Move(int by)
    {
        if (_quickFix is not { } q || q.NoteIds is not { Count: > 0 } ids)
        {
            return;
        }

        var at = _quickFixSelected is { } s ? ids.ToList().IndexOf(s) : -1;
        Select(ids[Math.Clamp(at < 0 ? 0 : at + by, 0, ids.Count - 1)], play: true);
    }

    private void Select(string id, bool play)
    {
        _quickFixSelected = id;
        ShowQuickFix();
        Score.Follow(id);
        if (play)
        {
            PlaySelected();
        }
    }

    /// <summary>Applies an edit, then lays the score out again and plays the edited note.</summary>
    private void QuickFixEdit(Func<QuickFixEditor, bool> edit)
    {
        if (_quickFix is not { } q)
        {
            return;
        }

        var before = q.NoteIds;
        if (!edit(q))
        {
            return;
        }

        // After undo/redo the selected note may be gone: keep the place in the score.
        if (_quickFixSelected is null || q.Note(_quickFixSelected) is null)
        {
            var at = _quickFixSelected is { } s ? before.ToList().IndexOf(s) : 0;
            var ids = q.NoteIds;
            _quickFixSelected = ids.Count == 0 ? null : ids[Math.Clamp(at, 0, ids.Count - 1)];
        }

        _ = RenderQuickFixAsync(play: true);
    }

    private async Task RenderQuickFixAsync(bool play)
    {
        if (_quickFix is not { } q || _loader is not { } loader || _quickFixEntry is not { } entry)
        {
            return;
        }

        var generation = ++_quickFixRender;
        _quickFixIssues = q.CheckMeasures();
        ShowQuickFix();
        if (play)
        {
            PlaySelected();
        }

        var place = new PracticePlace(SectionCheck.IsChecked == true, (int)FromBox.Value, (int)ToBox.Value, (int)FromPassBox.Value, Score.ScrollOffset, true);
        ScoreDocument doc;
        try
        {
            doc = await loader.LoadAsync(q.Xml, Score.WantedPageWidth);
        }
        catch (Exception ex) when (ex is FormatException or ObjectDisposedException)
        {
            Show(InfoBarSeverity.Warning, Strings.Get("NEditedScoreNotDrawn"), ex.Message);
            return;
        }

        if (generation != _quickFixRender || _quickFix != q || !Equals(_selection.CurrentKey, entry) || _closed)
        {
            return;
        }

        if (!doc.Timeline.ExpectedEvents(Hands.Both).Any())
        {
            Show(InfoBarSeverity.Warning, Strings.Get("NNoNotesLeft"), Strings.Get("NNoNotesLeftBody"));
            return;
        }

        CommitScore(doc, place);
        UpdateHighlights();
        if (_quickFixSelected is { } id)
        {
            Score.Follow(id);
        }
    }

    /// <summary>Quick fix's colours: the selected note, and the notes of measures that no longer add up.</summary>
    private void QuickFixHighlights()
    {
        var colors = new Dictionary<string, Color>();
        foreach (var issue in _quickFixIssues)
        {
            foreach (var id in issue.NoteIds)
            {
                colors[id] = FlaggedColor;
            }
        }

        if (_quickFixSelected is { } selected)
        {
            colors[selected] = SelectedColor;
        }

        Score.SetColors(colors);
        Keyboard.SetColors(new Dictionary<int, Color>());
    }

    private void ShowQuickFix()
    {
        if (_quickFix is not { } q)
        {
            return;
        }

        QuickFixNote.Text = _quickFixSelected is { } id && q.Note(id) is { } n
            ? Strings.Format("QuickFixNoteLine", n.MeasureNumber, n.Midi is { } m ? PitchName(m) : Strings.Get("RestWord"), NoteTypeName(n.Type),
                n.Dots > 0 ? Strings.Get("DottedSuffix") : "", n.InChord ? Strings.Get("InChordSuffix") : "", q.Dirty ? Strings.Get("UnsavedSuffix") : "")
            : Strings.Get("ClickNoteToFix");
        QuickFixIssues.Text = _quickFixIssues.Count == 0 ? "" : Strings.Format("QuickFixCheck", string.Join("; ", _quickFixIssues.Take(6).Select(i =>
            Strings.Format("MeasureBeats", i.MeasureNumber, Beats(i.Actual), Beats(i.Expected), Strings.Get(i.Overfull ? "TooLong" : "TooShort"))))
            + (_quickFixIssues.Count > 6 ? Strings.Format("MoreIssues", _quickFixIssues.Count - 6) : ""));
        QuickFixUndo.IsEnabled = q.CanUndo;
        QuickFixRedo.IsEnabled = q.CanRedo;
        QuickFixSave.IsEnabled = q.Dirty;
        QuickFixHighlights();

        static string Beats(double quarters) => quarters.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string PitchName(int midi) =>
        $"{new[] { "C", "C♯", "D", "E♭", "E", "F", "F♯", "G", "A♭", "A", "B♭", "B" }[midi % 12]}{(midi / 12) - 1}";

    /// <summary>Plays the selected note briefly (a rest is silent).</summary>
    private async void PlaySelected()
    {
        if (_quickFix?.Note(_quickFixSelected ?? "")?.Midi is not { } pitch)
        {
            return;
        }

        try
        {
            _quickFixSound ??= MidiInputService.FakePianoEnabled ? new SilentDemoOutput() : await SampledPianoOutput.OpenAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Runtime.InteropServices.COMException)
        {
            return;
        }

        if (_quickFixSounding >= 0)
        {
            _quickFixSound.NoteOff(_quickFixSounding);
        }

        _quickFixSound.NoteOn(pitch);
        _quickFixSounding = pitch;
        await Task.Delay(400);
        if (_quickFixSounding == pitch)
        {
            _quickFixSound.NoteOff(pitch);
            _quickFixSounding = -1;
        }
    }

    /// <summary>Writes the fixes to the stored score (the file watch knows it is ours, so it does not reload).</summary>
    private bool SaveQuickFix()
    {
        if (_quickFix is not { } q || _quickFixEntry is not { } entry)
        {
            return false;
        }

        if (!q.Dirty)
        {
            return true;
        }

        try
        {
            var xml = q.Xml;
            _scoreWatch?.Expect(new System.Text.UTF8Encoding(false).GetBytes(xml));
            ScoreImport.Overwrite(entry.Path, xml);
            q.MarkSaved();
            _quickFixOnDisk = xml;
            ShowQuickFix();
            Show(InfoBarSeverity.Success, Strings.Format("NSavedName", entry.Title), Strings.Get("NFixesSavedBody"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(InfoBarSeverity.Error, Strings.Format("NCouldNotSaveName", entry.Title), ex.Message);
            return false;
        }
    }

    /// <summary>Leaves quick fix, asking whether to save unsaved fixes (Cancel stays).</summary>
    private async Task EndQuickFixAsync()
    {
        if (_quickFix is not { } q || _quickFixEntry is not { } entry)
        {
            return;
        }

        if (q.Dirty)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Title = Strings.Get("SaveFixesTitle"),
                Content = Strings.Format("UnsavedFixes", entry.Title),
                PrimaryButtonText = Strings.Get("Save"),
                SecondaryButtonText = Strings.Get("Discard"),
                CloseButtonText = Strings.Get("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
            };
            var answer = await dialog.ShowAsync();
            if (answer == ContentDialogResult.None || _quickFix != q || (answer == ContentDialogResult.Primary && !SaveQuickFix()))
            {
                return;
            }

            if (answer == ContentDialogResult.Secondary)
            {
                StopQuickFix();
                await ReloadAsync(entry, await File.ReadAllBytesAsync(entry.Path));
                return;
            }
        }

        StopQuickFix();
        UpdateHighlights();
    }

    /// <summary>Another score was picked: fixes made so far are saved rather than lost.</summary>
    private void LeaveQuickFixForAnotherScore()
    {
        if (_quickFix is null)
        {
            return;
        }

        if (_quickFix.Dirty)
        {
            SaveQuickFix();
        }

        // Not drawn again with its fingering: the score is being replaced (that layout would be thrown away, and would
        // keep Verovio from the new score).
        StopQuickFix(redraw: false);
    }

    private void StopQuickFix(bool redraw = true)
    {
        _quickFix = null;
        _quickFixEntry = null;
        _quickFixSelected = null;
        _quickFixIssues = [];
        _quickFixRender++;
        QuickFixPanel.Visibility = Visibility.Collapsed;
        Score.NoteClicked -= OnQuickFixClicked; // picking notes stays on for setting fingers
        if (redraw)
        {
            _ = RedrawFingeringAsync();
        }
    }

    /// <summary>A MusicXML note type ("quarter", "16th") in the app language; an unknown type stays as it is.</summary>
    private static string NoteTypeName(string type)
    {
        if (string.IsNullOrEmpty(type))
        {
            return type;
        }

        var key = "NoteType" + char.ToUpperInvariant(type[0]) + type[1..];
        return Strings.Table.ContainsKey(key) ? Strings.Get(key) : type;
    }
}
