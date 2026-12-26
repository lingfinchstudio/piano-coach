using System.Collections.Concurrent;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace PianoCoach.App;

/// <summary>
/// The tokens of Theme.xaml (docs/ux.md Visual style) for code. A themed element built in code takes one of the Pc
/// styles, whose ThemeResource setters follow a live theme switch and high contrast; a brush made from a colour would
/// keep the theme it was made in. The keyboard colours are the same in every theme and are read as values; the score's
/// colours follow the theme through <see cref="ScoreTheme"/>.
/// </summary>
internal static class ThemeTokens
{
    // The fixed colours are read once: the keyboard looks them up on every draw.
    private static readonly ConcurrentDictionary<string, Color> FixedColors = new();

    /// <summary>The Theme.xaml style <paramref name="key"/>, for example "PcSecondaryText".</summary>
    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    /// <summary>A colour that does not change with the theme, such as a white key's (for example "PcKeyWhiteColor").</summary>
    public static Color Fixed(string key) => FixedColors.GetOrAdd(key, k => (Color)Application.Current.Resources[k]);
}
