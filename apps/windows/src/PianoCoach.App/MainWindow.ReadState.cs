using Microsoft.UI.Xaml;

namespace PianoCoach.App;

/// <summary>
/// The open piece or scale has one read state, from its settings read and the active profile's history read (Android #368):
/// Loading, Failed if either read failed, Ready once both were read. Start, Listen, a practice and Perform's Begin need
/// Ready; an edit made while Failed is not kept, and Try again reads both again, the files winning over the card.
/// </summary>
public sealed partial class MainWindow
{
    private enum ReadState
    {
        Loading,
        Failed,
        Ready,
    }

    // The active profile's history was never read because the read failed (not a later reload after a save).
    private bool _historyReadFailed;
    private Task _historyRead = Task.CompletedTask;

    private ReadState PieceReadState => SettingsReadFailed || _historyReadFailed ? ReadState.Failed : _historyLoaded ? ReadState.Ready : ReadState.Loading;

    /// <summary>The read state for <paramref name="entry"/>: its settings count only once it is the open piece.</summary>
    private ReadState ReadStateFor(ScoreEntry entry) =>
        (SettingsReadFailed && Equals(_selection.CurrentKey, entry)) || _historyReadFailed ? ReadState.Failed
        : _historyLoaded ? ReadState.Ready : ReadState.Loading;

    private void SyncDetailRead()
    {
        var state = ScoreBox.SelectedItem is ScoreEntry entry ? ReadStateFor(entry) : ReadState.Loading;
        DetailStart.IsEnabled = DetailListen.IsEnabled = state == ReadState.Ready;
        DetailReadNotice.Visibility = state == ReadState.Failed ? Visibility.Visible : Visibility.Collapsed;
        SyncDetailPerform();
    }

    /// <summary>Try again on the detail screen's notice: the only way a failed read is read again from there.</summary>
    private void OnDetailRetry(object sender, RoutedEventArgs e) => RetryReads();

    private void RefreshReadState()
    {
        SyncDetailRead();
        RefreshPerformance();
        if (_perf is null && _session is null && _tempo is null)
        {
            Refresh();
        }
    }

    /// <summary>The history was read (first, or by Try again): a practice that waited for it is set up, from the saved settings.</summary>
    private void HistoryBecameReady(bool afterFailure)
    {
        if (_score is not null && !_selection.Loading)
        {
            if (afterFailure)
            {
                ApplyPieceSettings(); // the file wins over edits made while the read failed
            }

            if (_perf is null && _session is null && _tempo is null && PieceReadState == ReadState.Ready)
            {
                NewSession();
            }
        }

        RefreshReadState();
    }

    /// <summary>Try again: reads the failed history and settings again for the profile still active.</summary>
    private async void RetryReads()
    {
        var profile = _profile?.Id;
        if (_historyReadFailed)
        {
            await LoadHistoryAsync();
        }

        if (_closed || profile is null || _profile?.Id != profile)
        {
            return;
        }

        if (SettingsReadFailed && PieceSettingsKey is { } key)
        {
            RetryPieceSettings(profile, key);
        }

        RefreshReadState();
    }
}
