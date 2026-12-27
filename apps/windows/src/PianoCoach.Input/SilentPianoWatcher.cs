namespace PianoCoach.Input;

/// <summary>Which input notice the window shows for the connected piano (<see cref="SilentPianoWatcher.Notice"/>).</summary>
public enum PianoInputNotice
{
    /// <summary>Nothing to say: no piano, a played note arrived, or nothing went wrong yet.</summary>
    None,

    /// <summary>
    /// The direct Bluetooth route was refused and Windows' port is being tried. Not a claim that input is dead: Windows'
    /// port may deliver notes, and the notice closes on the first played note.
    /// </summary>
    DirectRouteRefused,

    /// <summary>Connected but silent: the general list of what to try.</summary>
    Silent,

    /// <summary>Connected but silent, and Windows' Bluetooth MIDI driver may hold the piano: removing the pairing may help.</summary>
    SilentDriverMayHoldPiano,
}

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
    private SilentPianoCause _cause;
    private bool _directRouteRefused;
    private int? _heardConnection;
    private bool _onScreenUsed;
    private TimeSpan? _connectedAt;
    private TimeSpan? _takingSince;

    public SilentPianoWatcher(TimeSpan? patience = null) => Patience = patience ?? DefaultPatience;

    public TimeSpan Patience { get; }

    /// <summary>A piano (not the computer keyboard or a fake) was connected at <paramref name="now"/> as <paramref name="connection"/>.</summary>
    /// <param name="cause">What the silent notice suggests first (<see cref="SilentPianoAdvice"/>).</param>
    /// <param name="directRouteRefused">The direct Bluetooth route was refused, so Windows' port is being tried.</param>
    public void Connected(int connection, TimeSpan now, SilentPianoCause cause = SilentPianoCause.Unknown, bool directRouteRefused = false)
    {
        _connection = connection;
        _cause = cause;
        _directRouteRefused = directRouteRefused;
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

    /// <summary>
    /// The notice to show now. A played note on the connection clears every notice; the advice about Windows' driver comes
    /// only with silence, never merely because the direct route was refused.
    /// </summary>
    public PianoInputNotice Notice(TimeSpan now)
    {
        if (_connection is null || HeardCurrent)
        {
            return PianoInputNotice.None;
        }
        if (Silent(now))
        {
            return _cause == SilentPianoCause.WindowsDriverMayHoldPiano ? PianoInputNotice.SilentDriverMayHoldPiano : PianoInputNotice.Silent;
        }
        return _directRouteRefused ? PianoInputNotice.DirectRouteRefused : PianoInputNotice.None;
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
