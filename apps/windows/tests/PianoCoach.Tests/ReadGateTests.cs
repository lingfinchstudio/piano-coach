using PianoCoach.Practice;
using Xunit;

namespace PianoCoach.Tests;

public class ReadGateTests
{
    [Fact]
    public void AnOlderReadOfTheSameProfileAndPieceIsStale()
    {
        var gate = new ReadGate();
        var first = gate.Begin("a", "moonlight");
        gate.Begin("b", "moonlight"); // another profile was chosen
        var again = gate.Begin("a", "moonlight"); // and the first one again

        Assert.False(gate.IsCurrent(first, "a", "moonlight"));
        Assert.True(gate.IsCurrent(again, "a", "moonlight"));
    }

    [Fact]
    public void AReadForAnotherProfileOrPieceIsStale()
    {
        var gate = new ReadGate();
        var token = gate.Begin("a", "moonlight");

        Assert.False(gate.IsCurrent(token, "b", "moonlight"));
        Assert.False(gate.IsCurrent(token, "a", "arabesque"));
        Assert.False(gate.IsCurrent(token, null, "moonlight"));
        Assert.True(gate.IsCurrent(token, "a", "moonlight"));
    }

    [Fact]
    public void LeavingMakesEveryStartedReadStale()
    {
        var gate = new ReadGate();
        var token = gate.Begin("a");
        gate.Invalidate();

        Assert.False(gate.IsCurrent(token, "a"));
    }

    [Fact]
    public async Task AStaleRetryThatFailsLateWritesNothing()
    {
        // A read fails late after Back and a profile change; the newer read succeeded first.
        var gate = new ReadGate();
        var applied = new List<string>();
        var slow = new TaskCompletionSource<string>();
        var current = "a";
        async Task Read(Task<string> result, string profile)
        {
            var token = gate.Begin(profile);
            try
            {
                var sets = await result;
                if (gate.IsCurrent(token, current))
                {
                    applied.Add(sets);
                }
            }
            catch (IOException)
            {
                if (gate.IsCurrent(token, current))
                {
                    applied.Add("failed");
                }
            }
        }

        var stale = Read(slow.Task, "a");
        current = "b";
        await Read(Task.FromResult("b level 5"), "b");
        slow.SetException(new IOException("locked"));
        await stale;

        Assert.Equal("b level 5", Assert.Single(applied));
    }
}
