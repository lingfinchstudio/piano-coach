using System.Globalization;

namespace PianoCoach.App;

/// <summary>
/// The "Count-in 2/4" line of wait mode. It remembers the text it showed, so the end of the count-in clears exactly
/// that text in either language and keeps a result that replaced it, without reading the display text back.
/// </summary>
internal sealed class CountInLine(bool chinese)
{
    private string? _shown;

    /// <summary>The line for <paramref name="given"/> of <paramref name="beats"/> clicks, remembered as shown.</summary>
    public string Show(int given, int beats) =>
        _shown = string.Format(CultureInfo.CurrentCulture, Strings.Get("CountInProgress", chinese), given, beats);

    /// <summary>The text to show once the count-in is over: empty if <paramref name="current"/> is still its line.</summary>
    public string End(string current)
    {
        var shown = _shown;
        _shown = null;
        return shown is not null && current == shown ? "" : current;
    }
}
