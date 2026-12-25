using System.Collections.Concurrent;
using PianoCoach.App;

namespace PianoCoach.Tests;

/// <summary>ST-4: a UI-thread stall over 100 ms is one log line, however many probes would have queued behind it.</summary>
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
        _ui.Join(1000);
        _queue.Dispose();
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private bool Post(Action action) => _queue.TryAdd(action);

    [Fact]
    public async Task OneStallIsOneLogLine()
    {
        var log = new AppLog(_dir);
        using (var monitor = new UiStallMonitor(Post, log, intervalMs: 5))
        {
            await Task.Delay(100); // quick probes: no stall
            Post(() => Thread.Sleep(350));
            await Task.Delay(600);
            Assert.Equal(1, monitor.Stalls);
        }

        var lines = File.ReadAllLines(log.CurrentFile).Where(l => l.Contains("UI thread stalled", StringComparison.Ordinal)).ToList();
        var line = Assert.Single(lines);
        var ms = int.Parse(line[(line.IndexOf("stalled ", StringComparison.Ordinal) + 8)..].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(ms, 250, 2000);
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

        Assert.False(File.Exists(log.CurrentFile) && File.ReadAllText(log.CurrentFile).Contains("UI thread stalled", StringComparison.Ordinal));
    }
}
