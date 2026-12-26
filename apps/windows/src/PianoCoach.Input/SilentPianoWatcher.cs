namespace PianoCoach.Input;

/// <summary>
/// Notices a piano that is connected but sends nothing: no channel message since it was connected, while the practice
/// takes notes for <see cref="Patience"/> (counted from the connection or the start of taking notes, whichever is
/// later), or the player turns to the on-screen keyboard instead. The window then shows what to try. Any message from
/// the piano ends it for the connection. Times are any monotonic clock; not thread-safe (the UI thread drives it).
/// </summary>
public sealed class SilentPianoWatcher
{
    public static readonly TimeSpan DefaultPatience = TimeSpan.FromSeconds(10);

    private bool _connected;
    private bool _heard;
    private bool _onScreenUsed;
    private TimeSpan? _connectedAt;
    private TimeSpan? _takingSince;

    public SilentPianoWatcher(TimeSpan? patience = null) => Patience = patience ?? DefaultPatience;

    public TimeSpan Patience { get; }

    /// <summary>A piano (not the computer keyboard or a fake) was connected at <paramref name="now"/>.</summary>
    public void Connected(TimeSpan now)
    {
        _connected = true;
        _heard = false;
        _onScreenUsed = false;
        _connectedAt = now;
    }

    /// <summary>No piano is connected any more (disconnected, lost, or another kind of input chosen).</summary>
    public void Disconnected()
    {
        _connected = false;
        _connectedAt = null;
    }

    /// <summary>The connected piano sent a channel message (a key, the pedal).</summary>
    public void Heard() => _heard = true;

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
        if (_connected && !_heard)
        {
            _onScreenUsed = true;
        }
    }

    /// <summary>Whether to show the hint now.</summary>
    public bool Silent(TimeSpan now)
    {
        if (!_connected || _heard || _connectedAt is not { } connectedAt)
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
