using System.Diagnostics;
using Microsoft.UI.Dispatching;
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
        _input.ChannelMessageReceived += connection =>
        {
            // Once per connection: the watcher only needs to know the piano was heard at all.
            if (_input.IsCurrent(connection) && Interlocked.Exchange(ref _heardConnection, connection) != connection)
            {
                OnUi("Piano heard", () =>
                {
                    _silence.Heard();
                    UpdateSilentHint();
                });
            }
        };
    }

    /// <summary>A device was connected: a piano (not the computer keyboard or a test piano) is watched for silence.</summary>
    private void WatchForSilence(MidiDeviceEntry device)
    {
        if (device.Kind is MidiDeviceKind.Usb or MidiDeviceKind.Bluetooth)
        {
            _silence.Connected(_silenceClock.Elapsed);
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
            var cause = SilentPianoAdvice.Cause(device?.Kind == MidiDeviceKind.Bluetooth, _input.ConnectedPaired, device?.WindowsPortId is not null);
            _log.Info($"Hint shown: {device} is connected but no key signal has arrived (paired {_input.ConnectedPaired}, Windows port {device?.WindowsPortId is not null}, first suggestion {cause})");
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
