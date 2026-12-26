using System.Diagnostics;

namespace PianoCoach.App;

/// <summary>
/// ST-4: watches the UI thread from a thread of its own. When a probe has waited <see cref="ThresholdMs"/> it writes
/// "UI thread stalled" at once, from this thread, so a hang that never ends (one the watchdog later kills) still leaves
/// its record; when the thread frees up it writes "UI thread stall ended after N ms". One probe is in flight at a time,
/// so a stall is those two lines, not one per probe queued behind it. The log is local only: nothing is ever uploaded
/// (D4); CI attaches it to the run's artifacts.
/// </summary>
internal sealed class UiStallMonitor : IDisposable
{
    public const int ThresholdMs = 100;

    private readonly Func<Action, bool> _post;
    private readonly AppLog _log;
    private readonly int _intervalMs;
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;

    /// <param name="post">Queues an action on the UI thread (DispatcherQueue.TryEnqueue); false if it cannot.</param>
    public UiStallMonitor(Func<Action, bool> post, AppLog log, int intervalMs = 20)
    {
        _post = post;
        _log = log;
        _intervalMs = intervalMs;
        _thread = new Thread(Run) { IsBackground = true, Name = "UI stall monitor" };
        _thread.Start();
    }

    /// <summary>Stalls logged so far.</summary>
    public int Stalls => Volatile.Read(ref _stalls);

    private int _stalls;

    private void Run()
    {
        // Not disposed: a probe still queued when the monitor stops may set it later.
        var ran = new ManualResetEventSlim();
        while (!_stop.IsCancellationRequested)
        {
            ran.Reset();
            var posted = Stopwatch.GetTimestamp();
            if (!_post(ran.Set))
            {
                return; // the UI thread is gone (the app is closing)
            }

            try
            {
                if (!ran.Wait(ThresholdMs, _stop.Token))
                {
                    _log.Info($"UI thread stalled (over {ThresholdMs} ms, still blocked)");
                    Interlocked.Increment(ref _stalls); // after the line is written, so a count means the line is there
                    ran.Wait(_stop.Token);
                    _log.Info($"UI thread stall ended after {Math.Round(Stopwatch.GetElapsedTime(posted).TotalMilliseconds)} ms");
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _stop.Token.WaitHandle.WaitOne(_intervalMs);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _thread.Join(1000);
        _stop.Dispose();
    }
}
