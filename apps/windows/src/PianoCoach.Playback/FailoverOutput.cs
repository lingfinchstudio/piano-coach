using PianoCoach.Score;

namespace PianoCoach.Playback;

/// <summary>
/// Plays through <paramref name="primary"/> until <see cref="Fail"/> reports that its audio stopped (for example the
/// device's playback thread died). From then on nothing reaches the dead primary: <paramref name="failed"/> hears why
/// once, and the next commands go to <paramref name="fallback"/> (the Windows GS synth) once it is open. Commands sent
/// while it opens, or after it fails to open, are dropped.
/// </summary>
public sealed class FailoverOutput(IDemoOutput primary, Func<Task<IDemoOutput>> fallback, Action<Exception> failed) : IDemoOutput, IDisposable
{
    private readonly object _gate = new();
    private readonly IDemoOutput _primary = primary;
    private IDemoOutput? _current = primary;
    private Exception? _failure;
    private bool _disposed;

    /// <summary>Why the primary stopped, or null while it plays.</summary>
    public Exception? Failure
    {
        get
        {
            lock (_gate)
            {
                return _failure;
            }
        }
    }

    /// <summary>Completes once the fallback is open (or failed to open) after <see cref="Fail"/>.</summary>
    public Task Switched { get; private set; } = Task.CompletedTask;

    public void Fail(Exception cause)
    {
        lock (_gate)
        {
            if (_failure is not null || _disposed)
            {
                return;
            }
            _failure = cause;
            _current = null;
        }
        failed(cause);
        Switched = SwitchAsync();
    }

    public void NoteOn(int pitch) => Current?.NoteOn(pitch);

    public void NoteOn(int pitch, int velocity) => Current?.NoteOn(pitch, velocity);

    public void NoteOff(int pitch) => Current?.NoteOff(pitch);

    public void Sustain(bool down) => Current?.Sustain(down);

    public void AllNotesOff() => Current?.AllNotesOff();

    public void Dispose()
    {
        IDemoOutput? other;
        lock (_gate)
        {
            _disposed = true;
            other = _current;
            _current = null;
        }
        (_primary as IDisposable)?.Dispose();
        if (!ReferenceEquals(other, _primary))
        {
            (other as IDisposable)?.Dispose();
        }
    }

    private IDemoOutput? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    private async Task SwitchAsync()
    {
        try
        {
            var next = await fallback();
            lock (_gate)
            {
                if (!_disposed)
                {
                    _current = next;
                    return;
                }
            }
            (next as IDisposable)?.Dispose();
        }
        catch (Exception ex) when (!ParallelParse.IsFatal(ex))
        {
            failed(ex);
        }
    }
}
