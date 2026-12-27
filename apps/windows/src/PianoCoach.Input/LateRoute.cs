namespace PianoCoach.Input;

/// <summary>
/// A route of a connection that was still opening when the connection went ahead without it (a Bluetooth piano's direct
/// route, when Windows' MIDI port opened first). The route owns what its open sets up after that: once the open
/// settles, whatever it set up is released if it failed or the connection is no longer current (disconnected, replaced
/// or lost meanwhile, when the connection's own release may already have run). A route that opened on the current
/// connection is kept; the connection's release covers it from then on. The other routes are never touched.
/// </summary>
public static class LateRoute
{
    /// <summary>
    /// Watches <paramref name="open"/> and runs <paramref name="release"/> (which releases only this route's resources)
    /// if it fails, is cancelled or completes once <paramref name="isCurrent"/> is false. <paramref name="report"/> gets a
    /// line saying what happened. The returned task completes after that, and never faults.
    /// </summary>
    public static Task Own(Task open, Func<bool> isCurrent, Action release, Action<string>? report = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(isCurrent);
        ArgumentNullException.ThrowIfNull(release);
        return open.ContinueWith(
            settled =>
            {
                string why;
                if (settled.IsCompletedSuccessfully)
                {
                    if (isCurrent())
                    {
                        report?.Invoke("opened late; kept");
                        return;
                    }
                    why = "opened after its connection ended";
                }
                else
                {
                    why = settled.Exception?.GetBaseException().Message is { } error ? $"failed: {error}" : "was cancelled";
                }
                try
                {
                    release();
                    report?.Invoke($"{why}; released");
                }
                catch (Exception ex)
                {
                    report?.Invoke($"{why}; releasing it failed: {ex.Message}");
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }
}
