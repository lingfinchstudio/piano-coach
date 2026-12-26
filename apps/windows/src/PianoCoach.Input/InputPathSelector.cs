namespace PianoCoach.Input;

/// <summary>
/// Chooses between the routes one piano's notes can take to the app, e.g. a Bluetooth piano read both over its MIDI GATT
/// service directly and through the MIDI port Windows' own Bluetooth MIDI driver makes for it. Which one delivers
/// depends on the PC (Windows' driver may hold the piano's notifications), so all are opened and the first route that
/// delivers a channel message (a note, pedal, control) is kept; the others' messages are dropped from then on, so no note
/// counts twice. System real-time bytes (clock, active sensing) never choose a route. Thread-safe.
/// </summary>
public sealed class InputPathSelector
{
    private readonly object _lock = new();
    private readonly HashSet<string> _open = [];
    private readonly HashSet<string> _gone = [];

    /// <summary>The route chosen, or null until one has delivered a channel message.</summary>
    public string? Chosen
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        private set;
    }

    /// <summary>Raised once, with the route and its first channel message, when a route is chosen.</summary>
    public event Action<string, byte[]>? PathChosen;

    /// <summary><paramref name="path"/> is open and may deliver.</summary>
    public void Opened(string path)
    {
        lock (_lock)
        {
            _open.Add(path);
            _gone.Remove(path);
        }
    }

    /// <summary>
    /// Whether <paramref name="message"/> from <paramref name="path"/> is passed on: everything from the chosen route,
    /// nothing from the others, and before any choice only real-time bytes, until a channel message chooses its route.
    /// </summary>
    public bool Offer(string path, ReadOnlySpan<byte> message)
    {
        if (message.Length == 0)
        {
            return false;
        }
        bool chosenNow;
        lock (_lock)
        {
            if (Chosen is { } chosen)
            {
                return chosen == path;
            }
            if (!IsChannelMessage(message[0]))
            {
                return true;
            }
            Chosen = path;
            chosenNow = true;
        }
        if (chosenNow)
        {
            PathChosen?.Invoke(path, message.ToArray());
        }
        return true;
    }

    /// <summary>
    /// <paramref name="path"/> went away. Returns true if the piano is lost with it: it was the chosen route, or no route
    /// was chosen yet and no other open one is left.
    /// </summary>
    public bool Gone(string path)
    {
        lock (_lock)
        {
            if (!_open.Contains(path))
            {
                return false;
            }
            _gone.Add(path);
            return Chosen is { } chosen ? chosen == path : _open.All(_gone.Contains);
        }
    }

    /// <summary>A MIDI 1.0 channel status byte (0x80–0xEF): notes, controls, programs, pressure, pitch bend.</summary>
    public static bool IsChannelMessage(byte status) => status is >= 0x80 and < 0xF0;
}
