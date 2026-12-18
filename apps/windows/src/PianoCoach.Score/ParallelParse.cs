namespace PianoCoach.Score;

/// <summary>Parses items in parallel where a failure has a fallback (the score view's page drawings).</summary>
public static class ParallelParse
{
    /// <summary>
    /// Every item parsed, in order; null when parsing one failed in an ordinary way. Running out of memory or a
    /// cancellation is not ordinary: it is thrown, also from inside the aggregates parallel work wraps it in.
    /// </summary>
    public static List<T>? AllOrNull<TItem, T>(IReadOnlyList<TItem> items, Func<TItem, T> parse)
    {
        try
        {
            return items.AsParallel().AsOrdered().Select(parse).ToList();
        }
        catch (Exception e) when (!IsFatal(e))
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="e"/> is or holds (in any aggregate) an out-of-memory or a cancellation.</summary>
    public static bool IsFatal(Exception e) => e switch
    {
        OutOfMemoryException or OperationCanceledException => true,
        AggregateException a => a.InnerExceptions.Any(IsFatal),
        _ => e.InnerException is { } inner && IsFatal(inner),
    };
}
