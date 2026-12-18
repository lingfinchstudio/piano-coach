using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>The score view's page drawings parsed in parallel: an ordinary failure falls back, a fatal one is not hidden.</summary>
public sealed class ParallelParseTests
{
    // InsufficientMemoryException is an OutOfMemoryException a test may throw (the runtime reserves the base type).
    private static readonly int[] Pages = [.. Enumerable.Range(0, 16)];

    [Fact]
    public void ParsesEveryItemInOrder() =>
        Assert.Equal(Pages.Select(i => i * 2), ParallelParse.AllOrNull(Pages, i => i * 2));

    [Fact]
    public void AnOrdinaryFailureIsNull() =>
        Assert.Null(ParallelParse.AllOrNull(Pages, i => i == 7 ? throw new FormatException("bad svg") : i));

    [Fact]
    public void RunningOutOfMemoryInAWorkerIsThrown()
    {
        var e = Assert.ThrowsAny<Exception>(() => ParallelParse.AllOrNull(Pages, i => i == 7 ? throw new InsufficientMemoryException() : i));
        Assert.True(ParallelParse.IsFatal(e));
    }

    [Fact]
    public void ACancellationInAWorkerIsThrown()
    {
        var e = Assert.ThrowsAny<Exception>(() => ParallelParse.AllOrNull(Pages, i => i == 7 ? throw new OperationCanceledException() : i));
        Assert.True(ParallelParse.IsFatal(e));
    }

    [Fact]
    public void AFatalErrorNestedInAggregatesIsThrown() =>
        Assert.ThrowsAny<Exception>(() => ParallelParse.AllOrNull(Pages, i =>
            i == 7 ? throw new AggregateException(new FormatException(), new AggregateException(new InsufficientMemoryException())) : i));

    [Fact]
    public void AggregatesOfOrdinaryFailuresAreNull() =>
        Assert.Null(ParallelParse.AllOrNull(Pages, i =>
            i == 7 ? throw new AggregateException(new FormatException(), new AggregateException(new ArgumentException())) : i));
}
