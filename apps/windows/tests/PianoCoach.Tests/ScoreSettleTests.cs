using PianoCoach.App;

namespace PianoCoach.Tests;

/// <summary>A selection that settles after an early first page leaves the current score shown with its highlights.</summary>
public sealed class ScoreSettleTests
{
    private static (bool Restored, List<string> Calls) Settle(bool loading, string? earlyPageOf, string? current)
    {
        var calls = new List<string>();
        var restored = ScoreSettle.Settle(loading, earlyPageOf, current, () => calls.Add("restore"), l => calls.Add(l ? "loading" : "refresh"));
        return (restored, calls);
    }

    [Fact]
    public void AFailedLoadAfterItsEarlyPageRestoresTheCurrentScoreBeforeTheRefresh()
    {
        // B's first page was shown, B failed: A is current again, and its highlights are drawn after its pages return.
        var (restored, calls) = Settle(loading: false, earlyPageOf: "B", current: "A");
        Assert.True(restored);
        Assert.Equal(["restore", "refresh"], calls);
    }

    [Fact]
    public void ALoadSupersededAfterItsEarlyPageWaitsForTheNewOne()
    {
        // B's first page was shown, then C was chosen: still loading, C's own load settles the view.
        var (restored, calls) = Settle(loading: true, earlyPageOf: "B", current: "A");
        Assert.False(restored);
        Assert.Equal(["loading"], calls);
    }

    [Fact]
    public void ALoadThatBecameCurrentKeepsItsPages()
    {
        var (restored, calls) = Settle(loading: false, earlyPageOf: "B", current: "B");
        Assert.False(restored);
        Assert.Equal(["refresh"], calls);
        Assert.Equal(["refresh"], Settle(loading: false, earlyPageOf: null, current: "A").Calls);
    }
}
