using System.Collections.Concurrent;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace PianoCoach.App;

/// <summary>
/// The tokens of Theme.xaml (docs/ux.md Visual style) for code. A themed element built in code takes one of the Pc
/// styles, whose ThemeResource setters follow a live theme switch and high contrast; a brush made from a colour would
/// keep the theme it was made in. The score colours are the same in every theme and are read as values.
/// </summary>
internal static class ThemeTokens
{
    // The fixed colours are read once: the keyboard and the score look them up on every draw.
    private static readonly ConcurrentDictionary<string, Color> FixedColors = new();

    /// <summary>The Theme.xaml style <paramref name="key"/>, for example "PcSecondaryText".</summary>
    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    /// <summary>A colour that does not change with the theme, such as the score's ink (for example "PcScoreAccentInkColor").</summary>
    public static Color Fixed(string key) => FixedColors.GetOrAdd(key, k => (Color)Application.Current.Resources[k]);
}
