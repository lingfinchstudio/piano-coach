using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Input;

namespace PianoCoach.App;

/// <summary>
/// The hint for a piano that is connected but sends nothing (<see cref="SilentPianoWatcher"/>): what to try, shown while
/// the practice waits for notes and none arrive, or the player turns to the on-screen keyboard. It closes once the piano
/// is heard, and never covers another notice.
/// </summary>
public sealed partial class MainWindow
{
    private readonly SilentPianoWatcher _silence = new();
    private readonly Stopwatch _silenceClock = Stopwatch.StartNew();
    private DispatcherQueueTimer _silenceTimer = null!;
    private int _heardConnection;
    private PianoInputNotice _noticeShown;

    private void InitSilentPianoHint()
    {
        _silenceTimer = DispatcherQueue.CreateTimer();
        _silenceTimer.Interval = TimeSpan.FromSeconds(1);
        _silenceTimer.Tick += (_, _) => _log.Guard("Silent piano check", UpdateSilentHint, ReportFailure);
        _input.PlayedNoteReceived += connection =>
        {
            // Once per connection: the watcher only needs to know the piano was heard at all. Notes can arrive while
            // the connection is still opening; the watcher keeps them for when it is reported connected.
            if (_input.IsCurrent(connection) && Interlocked.Exchange(ref _heardConnection, connection) != connection)
            {
                OnUi("Piano heard", () =>
                {
                    if (!_input.IsCurrent(connection))
                    {
                        return; // replaced, disconnected or lost while this waited for the UI thread
                    }
                    _silence.Heard(connection);
                    UpdateSilentHint();
                });
            }
        };
    }

    /// <summary>
    /// A device was connected: a piano (not the computer keyboard or a test piano) is watched for silence. A Bluetooth
    /// piano whose direct route was refused while Windows has its own MIDI port for it (<see cref="SilentPianoAdvice.DriverHoldsPiano"/>)
    /// gets a notice that Windows' port is being tried; the advice to remove the pairing waits for silence.
    /// </summary>
    private void WatchForSilence(MidiDeviceEntry device)
    {
        if (device.Kind is MidiDeviceKind.Usb or MidiDeviceKind.Bluetooth && _input.ConnectedConnection is { } connection)
        {
            var bluetooth = device.Kind == MidiDeviceKind.Bluetooth;
            var refusal = _input.ConnectedGattRefusal;
            var paired = device.Paired || _input.ConnectedPaired;
            var windowsPort = device.WindowsPortId is not null;
            var refused = bluetooth && SilentPianoAdvice.DriverHoldsPiano(refusal, paired, windowsPort);
            var cause = SilentPianoAdvice.Cause(bluetooth, paired, windowsPort, refusal);
            if (refused)
            {
                _log.Info($"Direct route to {device} refused ({refusal}, paired {paired}) and Windows has its own MIDI port for it: trying that port");
            }
            _silence.Connected(connection, _silenceClock.Elapsed, cause, refused);
            _silenceTimer.Start();
            UpdateSilentHint();
        }
        else
        {
            StopWatchingForSilence();
        }
    }

    private void StopWatchingForSilence()
    {
        _silence.Disconnected();
        _silenceTimer.Stop();
        UpdateSilentHint();
    }

    /// <summary>The on-screen keyboard was played: with a silent piano connected, that is the moment to say why.</summary>
    private void OnScreenKeyForSilence()
    {
        _silence.OnScreenKey();
        UpdateSilentHint();
    }

    private static string NoticeTitle(PianoInputNotice notice) =>
        Strings.Get(notice == PianoInputNotice.DirectRouteRefused ? "NDirectRefused" : "NPianoSilent");

    /// <summary>
    /// Shows, replaces or closes this file's notice (<see cref="SilentPianoWatcher.Notice"/>). A played note closes it;
    /// another notice is never covered, and a notice the player closed is not shown again until it changes.
    /// </summary>
    private void UpdateSilentHint()
    {
        var now = _silenceClock.Elapsed;
        _silence.TakingNotes(PracticeRunning && !_selection.Loading, now);
        var notice = _silence.Notice(now);
        if (notice == _noticeShown)
        {
            return;
        }
        if (_noticeShown != PianoInputNotice.None && Notice.IsOpen && Notice.Title == NoticeTitle(_noticeShown))
        {
            Notice.IsOpen = false;
        }
        _noticeShown = PianoInputNotice.None;
        if (notice == PianoInputNotice.None || Notice.IsOpen)
        {
            return; // nothing to say, or another notice is up: tried again on the next check
        }
        _noticeShown = notice;
        var device = _connectedDevice;
        var refusal = _input.ConnectedGattRefusal;
        if (notice == PianoInputNotice.DirectRouteRefused)
        {
            _log.Info($"Notice: the direct route to {device} was refused ({refusal}); trying Windows' Bluetooth MIDI port");
            Show(InfoBarSeverity.Informational, NoticeTitle(notice), Strings.Format("NDirectRefusedBody", device, refusal));
            return;
        }
        var paired = device?.Paired == true || _input.ConnectedPaired;
        var windowsPort = device?.WindowsPortId is not null;
        _log.Info($"Hint shown: {device} is connected but no key signal has arrived (paired {paired}, Windows port {windowsPort}, "
            + $"direct route {refusal ?? "not refused"}, first suggestion {notice})");
        if (notice == PianoInputNotice.Silent)
        {
            Show(InfoBarSeverity.Warning, NoticeTitle(notice), Strings.Format("NPianoSilentBody", device));
            return;
        }
        Show(InfoBarSeverity.Warning, NoticeTitle(notice), Strings.Format("NPianoSilentDriverBody", device, device?.Name));
        var open = new Button { Content = Strings.Get("OpenBluetoothSettings") };
        AutomationProperties.SetAutomationId(open, "NoticeBluetoothSettings");
        open.Click += (_, _) => _log.Guard("Open Bluetooth settings", () =>
        {
            // Only opens the page: removing the pairing is the player's step; the app never unpairs or changes settings.
            _log.Info("Opening Windows Settings > Bluetooth & devices (ms-settings:bluetooth)");
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));
        }, ReportFailure);
        Notice.ActionButton = open;
    }
}
