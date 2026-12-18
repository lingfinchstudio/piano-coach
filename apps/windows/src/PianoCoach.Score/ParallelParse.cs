namespace PianoCoach.Score;

/// <summary>Parses items in parallel where a failure has a fallback (the score view's page drawings).</summary>
public static class ParallelParse
{
    /// <summary>
    /// Every item parsed, in order; null when parsing one failed in an ordinary way. Running out of memory or a
    /// cancellation is not ordinary: it is thrown, also from inside the aggregates parallel work wraps it in.
    /// </summary>
    public static List<T>? AllOrNull<TItem, T>(IReadOnlyList<TItem> items, Func<TItem, T> parse, CancellationToken cancel = default)
    {
        try
        {
            return items.AsParallel().AsOrdered().WithCancellation(cancel).Select(parse).ToList();
        }
        catch (Exception e) when (!IsFatal(e))
        {
            return null;
        }
    }

    /// <summary>Starts parsing <paramref name="items"/> in the background (<see cref="AllOrNull"/>), for a newer parse to supersede.</summary>
    public static BackgroundParse<T> Start<TItem, T>(IReadOnlyList<TItem> items, Func<TItem, T> parse)
        where T : IDisposable =>
        new(cancel => AllOrNull(items, parse, cancel));

    /// <summary>Whether <paramref name="e"/> is or holds (in any aggregate) an out-of-memory or a cancellation.</summary>
    public static bool IsFatal(Exception e) => e switch
    {
        OutOfMemoryException or OperationCanceledException => true,
        AggregateException a => a.InnerExceptions.Any(IsFatal),
        _ => e.InnerException is { } inner && IsFatal(inner),
    };
}

/// <summary>
/// A <see cref="ParallelParse.AllOrNull"/> in the background that newer items can supersede: <see cref="Abandon"/> stops
/// it, so a superseded parse neither keeps working nor fails unobserved.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Its token source has no timer: nothing to release.")]
public sealed class BackgroundParse<T>
    where T : IDisposable
{
    private readonly CancellationTokenSource _cancel = new();

    internal BackgroundParse(Func<CancellationToken, List<T>?> parse) => Result = Task.Run(() => parse(_cancel.Token), _cancel.Token);

    /// <summary>Every item parsed, in order; null when one failed in an ordinary way; faulted when one failed fatally.</summary>
    public Task<List<T>?> Result { get; }

    /// <summary>
    /// Stops the parse, whose results are no longer wanted: what it finished is disposed, and a fatal error it met (not its
    /// own stopping) goes to <paramref name="onFatal"/>. Completes when the parse has.
    /// </summary>
    public Task Abandon(Action<Exception> onFatal)
    {
        _cancel.Cancel();
        return Result.ContinueWith(
            t =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    foreach (var item in t.Result ?? [])
                    {
                        item.Dispose();
                    }
                }
                else if (t.Exception is { } e)
                {
                    onFatal(e.InnerExceptions.Count == 1 ? e.InnerException! : e);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }
}
