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

    private sealed class Doc : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task AnAbandonedParseThatFinishedDisposesWhatItParsed()
    {
        var parse = ParallelParse.Start(Pages, _ => new Doc());
        var docs = await parse.Result;
        Exception? fatal = null;
        await parse.Abandon(e => fatal = e);
        Assert.All(docs!, d => Assert.True(d.Disposed));
        Assert.Null(fatal);
    }

    [Fact]
    public async Task AnAbandonedParseStopsAndItsStoppingIsNotAnError()
    {
        using var gate = new ManualResetEventSlim();
        var parsed = 0;
        var items = Enumerable.Range(0, 100_000).ToList();
        var parse = ParallelParse.Start(items, _ =>
        {
            gate.Wait();
            Interlocked.Increment(ref parsed);
            return new Doc();
        });
        Exception? fatal = null;
        var abandoned = parse.Abandon(e => fatal = e);
        gate.Set();
        await abandoned;
        Assert.True(parse.Result.IsCanceled);
        Assert.True(parsed < items.Count, $"parsed all {parsed}");
        Assert.Null(fatal);
    }

    [Fact]
    public async Task AFatalErrorInAnAbandonedParseIsReported()
    {
        using var gate = new ManualResetEventSlim();
        var parse = ParallelParse.Start(Pages, i =>
        {
            gate.Wait();
            return i == 7 ? throw new InsufficientMemoryException() : new Doc();
        });
        var failed = parse.Result.ContinueWith(_ => { }, TaskScheduler.Default);
        Exception? fatal = null;
        gate.Set();
        await failed; // failed before it was abandoned
        await parse.Abandon(e => fatal = e);
        Assert.NotNull(fatal);
        Assert.True(ParallelParse.IsFatal(fatal));
    }

    [Fact]
    public async Task AnAbandonedParseThatFailedOrdinarilyReportsNothing()
    {
        var parse = ParallelParse.Start(Pages, i => i == 7 ? throw new FormatException() : new Doc());
        Assert.Null(await parse.Result);
        Exception? fatal = null;
        await parse.Abandon(e => fatal = e);
        Assert.Null(fatal);
    }
}
