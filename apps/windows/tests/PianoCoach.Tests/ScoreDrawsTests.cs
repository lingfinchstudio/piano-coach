using PianoCoach.App;

namespace PianoCoach.Tests;

/// <summary>The perf run times each stage of an open from its own draw: the early first page never stands for the whole score.</summary>
public sealed class ScoreDrawsTests
{
    [Fact]
    public void TheWholeScoreIsNotTimedFromTheEarlyFirstPage()
    {
        // The early page is drawn at generation 4 (and redrawn at 5 while still early); the score is committed at 7.
        ScoreDrawn[] draws = [new(100, 1, 0, 4, Early: true), new(150, 1, 0, 5, Early: true), new(300, 1, 0, 8)];

        Assert.Equal(300, ScoreDraws.Final(draws, 7)!.Value.At);
        Assert.Equal(100, ScoreDraws.EarlyPage(draws, 4)!.Value.At);
        // Even asked for an early generation, the final stage waits for the score itself.
        Assert.Equal(300, ScoreDraws.Final(draws, 4)!.Value.At);
        Assert.Null(ScoreDraws.Final(draws[..2], 4));
    }

    [Fact]
    public void AnOpenWithoutAnEarlyPageHasNone()
    {
        ScoreDrawn[] draws = [new(100, 1, 0, 8)];

        Assert.Null(ScoreDraws.EarlyPage(draws, -1));
        Assert.Null(ScoreDraws.EarlyPage(draws, 4));
        Assert.Equal(100, ScoreDraws.Final(draws, 8)!.Value.At);
    }
}
