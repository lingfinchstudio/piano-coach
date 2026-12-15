using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Practice;

namespace PianoCoach.App;

/// <summary>
/// W33 (R10.8, R14.7): each profile's practice settings per piece (not the mode or goal, which stay global), saved to piece-settings.json and put back on the
/// settings card when the piece opens or the profile changes. A piece without saved settings starts from the defaults.
/// </summary>
public sealed partial class MainWindow
{
    private PieceSettingsStore? _pieceSettingsStore;

    private PieceSettingsStore PieceSettingsStore => _pieceSettingsStore ??= new PieceSettingsStore(Path.Combine(HistoryDir, "piece-settings.json"));

    private string? PieceSettingsKey => _selection.CurrentKey is ScoreEntry entry ? ScoreIdOf(entry) : null;

    // The profile and piece whose saved settings could not be read: no practice starts and nothing is saved for it until
    // Try again reads them (a failed read is never a first use, #344 R1).
    private (string Profile, string Key)? _settingsReadFailed;

    private bool SettingsReadFailed =>
        _settingsReadFailed is { } failed && _profile?.Id == failed.Profile && PieceSettingsKey == failed.Key;

    /// <summary>The card's settings now; the defaults for a card that shows something it cannot keep.</summary>
    private PieceSettings CardSettings()
    {
        static int Whole(NumberBox box, int fallback) => double.IsNaN(box.Value) ? fallback : (int)Math.Round(box.Value);
        var from = Whole(FromBox, 1);
        return new PieceSettings(
            HandsBox.SelectedIndex switch { 1 => "Right", 2 => "Left", _ => "Both" },
            SectionCheck.IsChecked == true,
            from,
            Whole(FromPassBox, 1),
            Math.Max(from, Whole(ToBox, from)),
            Math.Clamp(Whole(TempoBox, 100), PieceSettings.MinTempo, PieceSettings.MaxTempo),
            MetronomeCheck.IsChecked == true,
            LadderCheck.IsChecked == true,
            ChunksCheck.IsChecked == true,
            HandsInTurnCheck.IsChecked == true && ChunksCheck.IsChecked != true);
    }

    /// <summary>Saves the card for the active profile and the current piece, after the user changed it.</summary>
    private void RememberPieceSettings()
    {
        if (_profile is not { } p || PieceSettingsKey is not { } key || _score is null || _selection.Loading || PieceReadState == ReadState.Failed)
        {
            return; // an edit made while a read failed is not kept: Try again lets the file win
        }

        if (!PieceSettingsStore.Remember(p.Id, key, CardSettings()) && PieceSettingsStore.NewSaveFailure)
        {
            Show(InfoBarSeverity.Warning, "Practice settings not saved",
                $"They apply now but could not be remembered for next time: {PieceSettingsStore.LastError}");
        }
    }

    /// <summary>
    /// Puts the active profile's saved settings for the current piece on the card (the defaults if there are none),
    /// fitted to the piece's measures. The caller starts the new session; no change handler runs meanwhile.
    /// </summary>
    private void ApplyPieceSettings()
    {
        if (_score is null)
        {
            return;
        }

        PieceSettings? saved = null;
        _settingsReadFailed = null;
        if (_profile is { } p && PieceSettingsKey is { } key)
        {
            saved = PieceSettingsStore.For(p.Id, key);
            if (PieceSettingsStore.ReadFailed)
            {
                _settingsReadFailed = (p.Id, key);
                _log.Info($"Practice settings could not be read: {PieceSettingsStore.LastError}");
                ShowReadFailed("Could not read the practice settings", PieceSettingsStore.LastError ?? "", () =>
                {
                    if (_historyReadFailed)
                    {
                        RetryReads(); // both reads failed: Try again reads both
                    }
                    else
                    {
                        RetryPieceSettings(p.Id, key);
                    }
                },
                    "Your settings for this piece are kept; try again in a moment.");
            }
        }

        SyncDetailRead();
        var first = (int)FromBox.Minimum;
        var last = (int)ToBox.Maximum;
        var firstScale = !SettingsReadFailed && FirstScale(saved);
        var s = saved ?? new PieceSettings("Both", false, Math.Max(first, 1), 1, last, 100, false, firstScale, false, false);
        var wasBatch = _batchSettings;
        _batchSettings = true;
        try
        {
            if (firstScale)
            {
                ModeBox.SelectedIndex = 1; // docs/ux.md Scales: tempo mode with the ladder; the mode stays global as for any piece
            }

            HandsBox.SelectedIndex = s.Hands switch { "Right" => 1, "Left" => 2, _ => 0 };
            TempoBox.Value = s.TempoPercent;
            var from = Math.Clamp(s.From, first, last);
            FromBox.Value = from;
            ToBox.Value = Math.Clamp(s.To, from, last);
            FromPassBox.Value = Math.Clamp(s.FromPass, 1, (int)FromPassBox.Maximum);
            SectionCheck.IsChecked = s.SectionOn;
            MetronomeCheck.IsChecked = s.Metronome;
            LadderCheck.IsChecked = s.Ladder;
            if (s.Ladder)
            {
                RhythmCheck.IsChecked = false; // P6: rhythm is not kept per piece; a piece's ladder turns it off
            }
            ChunksCheck.IsChecked = s.Chunks;
            HandsInTurnCheck.IsChecked = s.HandsInTurn && !s.Chunks;
        }
        finally
        {
            _batchSettings = wasBatch;
        }

        SyncHandsInTurn();
        SyncTempoBox();
        SyncLadderVisibility();
        // A read that found no settings for a scale saves its first-use defaults at once (#337 R1); a failed read saves nothing.
        if (firstScale && !_historyReadFailed && _profile is { } profile && PieceSettingsKey is { } scaleKey
            && !PieceSettingsStore.Remember(profile.Id, scaleKey, CardSettings()) && PieceSettingsStore.NewSaveFailure)
        {
            Show(InfoBarSeverity.Warning, "Practice settings not saved",
                $"They apply now but could not be remembered for next time: {PieceSettingsStore.LastError}");
        }
    }

    /// <summary>Try again on unreadable settings: applies only while the same profile and piece are open.</summary>
    private void RetryPieceSettings(string profileId, string key)
    {
        if (_profile?.Id != profileId || PieceSettingsKey != key || !SettingsReadFailed || _selection.Loading)
        {
            return;
        }

        _log.Info("Practice settings are read again");
        NewSession();
    }
}
