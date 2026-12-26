using System.Globalization;

namespace PianoCoach.App;

/// <summary>An opaque sRGB colour.</summary>
internal readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Parses "#RRGGBB" (or "#AARRGGBB", whose alpha is ignored).</summary>
    public static Rgb Parse(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var digits = hex.Trim().TrimStart('#');
        if (digits.Length == 8)
        {
            digits = digits[2..];
        }

        if (digits.Length != 6 || !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"Not a colour: {hex}");
        }

        return new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>"#RRGGBB", as SVG takes it.</summary>
    public string Hex => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    /// <summary>WCAG 2.x relative luminance.</summary>
    public double Luminance => (0.2126 * Linear(R)) + (0.7152 * Linear(G)) + (0.0722 * Linear(B));

    /// <summary>WCAG 2.x contrast ratio of two colours (1 to 21).</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var (la, lb) = (a.Luminance, b.Luminance);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>This colour drawn with <paramref name="alpha"/> over <paramref name="under"/>.</summary>
    public Rgb Over(Rgb under, byte alpha)
    {
        byte Mix(byte top, byte bottom) => (byte)Math.Round(((top * alpha) + (bottom * (255 - alpha))) / 255.0);
        return new Rgb(Mix(R, under.R), Mix(G, under.G), Mix(B, under.B));
    }

    public override string ToString() => Hex;

    private static double Linear(byte channel)
    {
        var v = channel / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }
}

/// <summary>A colour of the score palette.</summary>
internal enum ScoreRole
{
    Paper,
    Ink,
    SecondaryInk,
    Accent,
    Ok,
    Err,
    Timing,
}

/// <summary>
/// The score's colours in one theme (docs/ux.md Visual style): the paper is white in light and near-black in dark with
/// light notes; high contrast takes the user's system colours. The note states (expected/current, played, wrong, demo
/// and timing) keep their meaning in every theme. Theme.xaml's PcScore colours are the same values for XAML.
/// </summary>
internal sealed record ScorePalette(
    string Name,
    Rgb Paper,
    Rgb Ink,
    Rgb SecondaryInk,
    Rgb Accent,
    Rgb Ok,
    Rgb Err,
    Rgb Timing,
    byte MeasureAlpha,
    byte TintAlpha)
{
    /// <summary>The colours a note is drawn in to show its state.</summary>
    public static readonly IReadOnlyList<ScoreRole> States = [ScoreRole.Accent, ScoreRole.Ok, ScoreRole.Err, ScoreRole.Timing];

    /// <summary>White paper with near-black ink.</summary>
    public static ScorePalette Light { get; } = new(
        "light",
        Paper: Rgb.Parse("#FFFFFF"),
        Ink: Rgb.Parse("#16181D"),
        SecondaryInk: Rgb.Parse("#5B6270"),
        Accent: Rgb.Parse("#2F5BD3"),
        Ok: Rgb.Parse("#24773A"),
        Err: Rgb.Parse("#C92A2A"),
        Timing: Rgb.Parse("#9C5A14"),
        MeasureAlpha: 0x40,
        TintAlpha: 0x30);

    /// <summary>
    /// Near-black paper with light ink; the states are the dark theme's accent, ok, err and timing tokens. The current
    /// measure and hotspot tints are lighter than in light so every note on them still reads at 4.5:1.
    /// </summary>
    public static ScorePalette Dark { get; } = new(
        "dark",
        Paper: Rgb.Parse("#16181D"),
        Ink: Rgb.Parse("#D9DCE3"),
        SecondaryInk: Rgb.Parse("#A6ADBA"),
        Accent: Rgb.Parse("#7C9CF5"),
        Ok: Rgb.Parse("#5CC07A"),
        Err: Rgb.Parse("#F07171"),
        Timing: Rgb.Parse("#F0A85C"),
        MeasureAlpha: 0x2E,
        TintAlpha: 0x24);

    /// <summary>
    /// High contrast: the paper is the window colour and the ink its text colour; the expected note is the hyperlink
    /// colour and the other states the selection colour, as Theme.xaml's high-contrast brushes are. Words, not colour,
    /// tell the wrong, timing and played states apart there.
    /// </summary>
    public static ScorePalette HighContrast(Rgb window, Rgb windowText, Rgb hotlight, Rgb highlight) => new(
        "high contrast",
        Paper: window,
        Ink: windowText,
        SecondaryInk: windowText,
        Accent: hotlight,
        Ok: highlight,
        Err: highlight,
        Timing: highlight,
        MeasureAlpha: 0x40,
        TintAlpha: 0x30);

    public Rgb this[ScoreRole role] => role switch
    {
        ScoreRole.Paper => Paper,
        ScoreRole.Ink => Ink,
        ScoreRole.SecondaryInk => SecondaryInk,
        ScoreRole.Accent => Accent,
        ScoreRole.Ok => Ok,
        ScoreRole.Err => Err,
        ScoreRole.Timing => Timing,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };

    /// <summary>The colour a note in <paramref name="state"/> is drawn in.</summary>
    public Rgb this[NoteState state] => this[RoleFor(state)];

    /// <summary>The palette colour that shows <paramref name="state"/> in every theme.</summary>
    public static ScoreRole RoleFor(NoteState state) => state switch
    {
        NoteState.Expected or NoteState.Selected => ScoreRole.Accent,
        NoteState.Played => ScoreRole.Ok,
        NoteState.Wrong => ScoreRole.Err,
        NoteState.Timing or NoteState.Demo or NoteState.Flagged => ScoreRole.Timing,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}

/// <summary>What a coloured note shows. The state is kept, not its colour: a theme switch draws it in the new palette.</summary>
internal enum NoteState
{
    /// <summary>The note to play now.</summary>
    Expected,

    /// <summary>Played right.</summary>
    Played,

    /// <summary>Played wrong.</summary>
    Wrong,

    /// <summary>Missed or off the beat.</summary>
    Timing,

    /// <summary>Sounding in the demo.</summary>
    Demo,

    /// <summary>Picked in quick fix.</summary>
    Selected,

    /// <summary>In a measure quick fix flags.</summary>
    Flagged,
}

/// <summary>
/// The state of each coloured note, by element id. Colours are worked out from the states in the palette asked for, so
/// a theme switch (high contrast included, whose system colours may coincide) never has to tell a state from a colour.
/// </summary>
internal sealed class NoteStates
{
    private readonly Dictionary<string, NoteState> _states = new(StringComparer.Ordinal);

    public int Count => _states.Count;

    public IReadOnlyDictionary<string, NoteState> States => _states;

    /// <summary>Replaces every state with <paramref name="states"/>; returns the ids set, changed or cleared.</summary>
    public IReadOnlyList<string> Set(IReadOnlyDictionary<string, NoteState> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        var changed = _states.Keys.Where(id => !states.ContainsKey(id)).ToList();
        foreach (var id in changed)
        {
            _states.Remove(id);
        }

        foreach (var (id, state) in states)
        {
            if (_states.TryGetValue(id, out var old) && old == state)
            {
                continue;
            }

            _states[id] = state;
            changed.Add(id);
        }

        return changed;
    }

    public void Clear() => _states.Clear();

    /// <summary>The colour of <paramref name="id"/> in <paramref name="palette"/>; null for a note drawn in the ink.</summary>
    public Rgb? ColorOf(string id, ScorePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        return _states.TryGetValue(id, out var state) ? palette[state] : null;
    }
}
