namespace PianoCoach.Input;

/// <summary>
/// Limits repeated diagnostic lines: at most one line per key per <see cref="Interval"/>. The line let through after a
/// quiet spell says how many were held back, so a flood (clock bytes, a stream of dropped notes) never fills the log
/// and is still counted. Thread-safe.
/// </summary>
public sealed class LogThrottle(TimeSpan interval, Func<DateTime>? now = null)
{
    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);
    private readonly Dictionary<string, (DateTime Last, int Held)> _keys = [];
    private readonly object _lock = new();

    public TimeSpan Interval { get; } = interval;

    /// <summary>The line to write for <paramref name="message"/> under <paramref name="key"/>, or null to hold it back.</summary>
    public string? Next(string key, string message)
    {
        lock (_lock)
        {
            var at = _now();
            if (_keys.TryGetValue(key, out var seen) && at - seen.Last < Interval)
            {
                _keys[key] = (seen.Last, seen.Held + 1);
                return null;
            }
            _keys[key] = (at, 0);
            return seen.Held > 0 ? $"{message} (+{seen.Held} more like it held back)" : message;
        }
    }
}
