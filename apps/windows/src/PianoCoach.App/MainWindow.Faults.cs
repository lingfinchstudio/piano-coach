using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using PianoCoach.Input;

namespace PianoCoach.App;

public sealed partial class MainWindow
{
    /// <summary>
    /// Test mode only (fake piano): PIANOCOACH_FAULT_TEST=1 stalls the UI thread once for 300 ms and throws once from a
    /// XAML callback after the first frame, then logs that the app is still running (ST-4, tests/ui/FaultCaptureE2E.ps1):
    /// each must leave exactly one log line, the stall from <see cref="UiStallMonitor"/>, the throw with its stack from
    /// App's unhandled-exception handler.
    /// </summary>
    private void StartFaultTest()
    {
        if (!MidiInputService.FakePianoEnabled || Environment.GetEnvironmentVariable("PIANOCOACH_FAULT_TEST") != "1")
        {
            return;
        }

        EventHandler<object>? first = null;
        first = (_, _) =>
        {
            CompositionTarget.Rendering -= first;
            _log.Info("Fault test: stall");
            Thread.Sleep(300);
            _log.Info("Fault test: stall ended");
            // A XAML callback, like the app's event handlers: App.OnUnhandledException logs it and the app goes on.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _log.Info("Fault test: throw");
                _ = Task.Delay(500).ContinueWith(_ => OnUi("Fault test", () => _log.Info("Fault test: still running")), TaskScheduler.Default);
                throw new InvalidOperationException("Fault test throw");
            };
            timer.Start();
        };
        CompositionTarget.Rendering += first;
    }
}
