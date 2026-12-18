namespace PianoCoach.App;

/// <summary>
/// A drawing pass of <see cref="ScoreView"/>: when it ended (<see cref="System.Diagnostics.Stopwatch"/> timestamp), its
/// time, the part spent building page documents, the content generation it drew, and the part spent opening and closing
/// drawing sessions (waiting for the surface). <paramref name="Early"/>: the view
/// showed only the early first page of a score still loading (<c>ScoreView.ShowEarly</c>), not the score itself.
/// </summary>
public readonly record struct ScoreDrawn(long At, double DrawMs, double DocumentsMs, long Generation, double SurfaceMs = 0, bool Early = false);

/// <summary>Picks the drawing passes the perf run times; each stage waits for its own draw.</summary>
public static class ScoreDraws
{
    /// <summary>The first pass that drew the whole score at <paramref name="generation"/> (or later), never an early page.</summary>
    public static ScoreDrawn? Final(IEnumerable<ScoreDrawn> draws, long generation) =>
        draws.Where(d => !d.Early && d.Generation >= generation).Cast<ScoreDrawn?>().FirstOrDefault();

    /// <summary>The first pass that drew the early page shown at <paramref name="earlyGeneration"/>; none when no early page was shown (negative).</summary>
    public static ScoreDrawn? EarlyPage(IEnumerable<ScoreDrawn> draws, long earlyGeneration) =>
        earlyGeneration < 0 ? null : draws.Where(d => d.Early && d.Generation >= earlyGeneration).Cast<ScoreDrawn?>().FirstOrDefault();
}
