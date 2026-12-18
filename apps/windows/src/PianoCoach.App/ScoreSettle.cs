namespace PianoCoach.App;

/// <summary>What the score view shows once a score selection settles (no Win2D/WinUI types: unit-tested).</summary>
public static class ScoreSettle
{
    /// <summary>
    /// When no load is pending and the early first page shown is of a score that did not become current (it failed, or
    /// another selection took its place), <paramref name="restore"/> brings back the current score's pages; then
    /// <paramref name="setLoading"/> runs. In that order: new pages clear the view's highlights, which the refresh after a
    /// load (setLoading false) draws again. Returns whether it restored.
    /// </summary>
    public static bool Settle(bool loading, object? earlyPageOf, object? current, Action restore, Action<bool> setLoading)
    {
        var restored = !loading && earlyPageOf is not null && !Equals(earlyPageOf, current);
        if (restored)
        {
            restore();
        }

        setLoading(loading);
        return restored;
    }
}
