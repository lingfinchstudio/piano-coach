using System.Collections.Concurrent;
using PianoCoach.App;

namespace PianoCoach.Tests;

/// <summary>ST-4: a UI-thread stall over 100 ms is logged while it lasts, then once when it ends, however many probes would have queued behind it.</summary>
public sealed class UiStallMonitorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pc-stall-" + Guid.NewGuid().ToString("N"));
    private readonly BlockingCollection<Action> _queue = [];
    private readonly Thread _ui;

    public UiStallMonitorTests()
    {
        _ui = new Thread(() =>
        {
            foreach (var action in _queue.GetConsumingEnumerable())
            {
                action();
            }
        })
        { IsBackground = true, Name = "Fake UI thread" };
        _ui.Start();
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        // A fake UI thread still blocked by a failed test keeps the queue: disposing it under the worker would crash the test host.
        if (_ui.Join(5000))
        {
            _queue.Dispose();
        }

        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private bool Post(Action action) => _queue.TryAdd(action);

    [Fact]
    public async Task OneStallIsOneStartAndOneEndLine()
    {
        var log = new AppLog(_dir);
        using (var monitor = new UiStallMonitor(Post, log, intervalMs: 5))
        {
            await Task.Delay(100); // quick probes: no stall
            Post(() => Thread.Sleep(350));
            await Task.Delay(600);
            Assert.Equal(1, monitor.Stalls);
        }

        var lines = File.ReadAllLines(log.CurrentFile).Where(l => l.Contains("UI thread stall", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Contains("UI thread stalled", lines[0], StringComparison.Ordinal);
        var ms = int.Parse(lines[1][(lines[1].IndexOf("ended after ", StringComparison.Ordinal) + 12)..].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(ms, 250, 2000);
    }

    [Fact]
    public async Task AHangIsLoggedWhileItLasts()
    {
        var log = new AppLog(_dir);
        using var release = new ManualResetEventSlim();
        using (var monitor = new UiStallMonitor(Post, log, intervalMs: 5))
        {
            Post(() => release.Wait(10_000));
            try
            {
                var deadline = Environment.TickCount64 + 5000;
                while (monitor.Stalls == 0 && Environment.TickCount64 < deadline)
                {
                    await Task.Delay(20);
                }

                Assert.Equal(1, monitor.Stalls);
                var text = File.ReadAllText(log.CurrentFile);
                Assert.Contains("UI thread stalled", text, StringComparison.Ordinal);
                Assert.DoesNotContain("stall ended", text, StringComparison.Ordinal);
            }
            finally
            {
                release.Set();
            }
        }
    }

    [Fact]
    public async Task NoStallNoLine()
    {
        var log = new AppLog(_dir);
        using (var monitor = new UiStallMonitor(Post, log, intervalMs: 5))
        {
            for (var i = 0; i < 10; i++)
            {
                Post(() => Thread.Sleep(20));
                await Task.Delay(30);
            }

            Assert.Equal(0, monitor.Stalls);
        }

        Assert.False(File.Exists(log.CurrentFile) && File.ReadAllText(log.CurrentFile).Contains("UI thread stall", StringComparison.Ordinal));
    }
}
