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
    private bool _silenceShown;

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

    /// <summary>A device was connected: a piano (not the computer keyboard or a test piano) is watched for silence.</summary>
    private void WatchForSilence(MidiDeviceEntry device)
    {
        if (device.Kind is MidiDeviceKind.Usb or MidiDeviceKind.Bluetooth && _input.ConnectedConnection is { } connection)
        {
            _silence.Connected(connection, _silenceClock.Elapsed);
            _silenceTimer.Start();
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

    /// <summary>
    /// Right after a Bluetooth piano connected through Windows' port because its direct route was refused while Windows'
    /// Bluetooth MIDI driver holds it (<see cref="SilentPianoAdvice.DriverHoldsPiano"/>): says so at once, with the user's
    /// step and a button that only opens Windows' Bluetooth settings. The app never unpairs or changes pairing itself.
    /// </summary>
    private void ShowDriverHoldIfRefused(MidiDeviceEntry device)
    {
        var refusal = _input.ConnectedGattRefusal;
        var paired = device.Paired || _input.ConnectedPaired;
        var windowsPort = device.WindowsPortId is not null;
        if (device.Kind != MidiDeviceKind.Bluetooth || !SilentPianoAdvice.DriverHoldsPiano(refusal, paired, windowsPort))
        {
            return;
        }
        _log.Info($"Driver hold: the direct route to {device} was refused ({refusal}, paired {paired}) and Windows has its own MIDI port for it; "
            + "asked the player to remove it in Settings > Bluetooth & devices and connect again (Windows' port is used meanwhile)");
        Show(InfoBarSeverity.Warning, Strings.Get("NDriverHolds"), Strings.Format("NDriverHoldsBody", device.Name, device));
        var open = new Button { Content = Strings.Get("OpenBluetoothSettings") };
        AutomationProperties.SetAutomationId(open, "NoticeBluetoothSettings");
        open.Click += (_, _) => _log.Guard("Open Bluetooth settings", () =>
        {
            _log.Info("Opening Windows Settings > Bluetooth & devices (ms-settings:bluetooth)");
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));
        }, ReportFailure);
        Notice.ActionButton = open;
    }

    private void UpdateSilentHint()
    {
        var now = _silenceClock.Elapsed;
        _silence.TakingNotes(PracticeRunning && !_selection.Loading, now);
        var silent = _silence.Silent(now);
        var title = Strings.Get("NPianoSilent");
        if (silent && !_silenceShown && !(Notice.IsOpen && Notice.Title != title))
        {
            _silenceShown = true;
            var device = _connectedDevice;
            var paired = device?.Paired == true || _input.ConnectedPaired;
            var windowsPort = device?.WindowsPortId is not null;
            var refusal = _input.ConnectedGattRefusal;
            var cause = SilentPianoAdvice.DriverHoldsPiano(refusal, paired, windowsPort) ? SilentPianoCause.WindowsDriverMayHoldPiano
                : SilentPianoAdvice.Cause(device?.Kind == MidiDeviceKind.Bluetooth, paired, windowsPort);
            _log.Info($"Hint shown: {device} is connected but no key signal has arrived (paired {paired}, Windows port {windowsPort}, direct route {refusal ?? "not refused"}, first suggestion {cause})");
            var body = cause == SilentPianoCause.WindowsDriverMayHoldPiano ? "NPianoSilentDriverBody" : "NPianoSilentBody";
            Show(InfoBarSeverity.Warning, title, Strings.Format(body, device));
        }
        else if (!silent && _silenceShown)
        {
            _silenceShown = false;
            if (Notice.IsOpen && Notice.Title == title)
            {
                Notice.IsOpen = false;
            }
        }
    }
}
