using PianoCoach.Input;

namespace PianoCoach.Tests;

/// <summary>
/// A device open that never finishes (as a Bluetooth call Windows never completes) must not keep Connect waiting for ever:
/// it times out, and a disconnect or a new connect gives it up at once.
/// </summary>
public class InputConnectionsTests
{
    [Fact]
    [Trait("Regression", "#176")]
    public async Task AnOpenThatNeverFinishesTimesOutAndTheNextConnectWorks()
    {
        using var input = new InputConnections<string, Link>();
        var hung = new TaskCompletionSource();
        Link? first = null;

        await Assert.ThrowsAsync<TimeoutException>(() =>
            input.ConnectAsync("FP-10 (Bluetooth)", _ => first = new Link(), _ => hung.Task, timeout: TimeSpan.FromMilliseconds(50)));

        Assert.Null(input.Connected);
        Assert.Equal(1, first!.Disposals);
        Assert.True(await input.ConnectAsync("Fake piano", _ => new Link(), _ => Task.CompletedTask, timeout: TimeSpan.FromSeconds(5)));
        Assert.Equal("Fake piano", input.Connected);

        // The given-up open finishes late: its link is released again (whatever it set meanwhile), the new one stays.
        hung.SetException(new InvalidOperationException("late"));
        await WaitFor(() => first.Disposals == 2);
        Assert.Equal("Fake piano", input.Connected);
    }

    [Fact]
    public async Task DisconnectGivesUpAnOpenStillWaiting()
    {
        using var input = new InputConnections<string, Link>();
        var hung = new TaskCompletionSource();
        Link? link = null;
        var connecting = input.ConnectAsync("FP-10 (Bluetooth)", _ => link = new Link(), _ => hung.Task, timeout: TimeSpan.FromMinutes(5));

        input.Disconnect();

        Assert.False(await connecting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(input.Connected);
        Assert.Equal(1, link!.Disposals);
        hung.SetResult();
        await WaitFor(() => link.Disposals == 2);
        Assert.Null(input.Connected);
    }

    [Fact]
    public async Task ConnectingAnotherDeviceReplacesAnOpenStillWaiting()
    {
        using var input = new InputConnections<string, Link>();
        var hung = new TaskCompletionSource();
        var first = input.ConnectAsync("FP-10 (Bluetooth)", _ => new Link(), _ => hung.Task);

        Assert.True(await input.ConnectAsync("Computer keyboard", _ => new Link(), _ => Task.CompletedTask));

        Assert.False(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("Computer keyboard", input.Connected);
        hung.SetResult();
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private sealed class Link : IDisposable
    {
        private int _disposals;

        public int Disposals => Volatile.Read(ref _disposals);

        public void Dispose() => Interlocked.Increment(ref _disposals);
    }
}
