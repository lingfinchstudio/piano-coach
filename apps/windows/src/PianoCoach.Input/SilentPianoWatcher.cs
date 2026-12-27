namespace PianoCoach.Input;

/// <summary>
/// Notices a piano that is connected but sends nothing: no played note on its connection, while the practice takes
/// notes for <see cref="Patience"/> (counted from the connection or the start of taking notes, whichever is later), or
/// the player turns to the on-screen keyboard instead. The window then shows what to try. A played note on the
/// connection ends it for that connection, whether it came before or after the connection was reported as made: notes
/// can arrive while the connection is still opening. Controls, the pedal and real-time bytes are not notes and are not
/// reported here. Times are any monotonic clock; not thread-safe (the UI thread drives it).
/// </summary>
public sealed class SilentPianoWatcher
{
    public static readonly TimeSpan DefaultPatience = TimeSpan.FromSeconds(10);

    private int? _connection;
    private int? _heardConnection;
    private bool _onScreenUsed;
    private TimeSpan? _connectedAt;
    private TimeSpan? _takingSince;

    public SilentPianoWatcher(TimeSpan? patience = null) => Patience = patience ?? DefaultPatience;

    public TimeSpan Patience { get; }

    /// <summary>A piano (not the computer keyboard or a fake) was connected at <paramref name="now"/> as <paramref name="connection"/>.</summary>
    public void Connected(int connection, TimeSpan now)
    {
        _connection = connection;
        _onScreenUsed = false;
        _connectedAt = now;
    }

    /// <summary>No piano is connected any more (disconnected, lost, or another kind of input chosen).</summary>
    public void Disconnected()
    {
        _connection = null;
        _connectedAt = null;
    }

    /// <summary>A key was played on <paramref name="connection"/>; it may come before <see cref="Connected"/> for it.</summary>
    public void Heard(int connection) => _heardConnection = connection;

    private bool HeardCurrent => _connection is { } connection && _heardConnection == connection;

    /// <summary>Whether the practice takes notes now (running, not paused, no demo, no score loading).</summary>
    public void TakingNotes(bool taking, TimeSpan now)
    {
        if (!taking)
        {
            _takingSince = null;
        }
        else
        {
            _takingSince ??= now;
        }
    }

    /// <summary>A key of the on-screen keyboard was pressed.</summary>
    public void OnScreenKey()
    {
        if (_connection is not null && !HeardCurrent)
        {
            _onScreenUsed = true;
        }
    }

    /// <summary>Whether to show the hint now.</summary>
    public bool Silent(TimeSpan now)
    {
        if (_connection is null || HeardCurrent || _connectedAt is not { } connectedAt)
        {
            return false;
        }
        if (_onScreenUsed)
        {
            return true;
        }
        return _takingSince is { } since && now - (since > connectedAt ? since : connectedAt) >= Patience;
    }
}
