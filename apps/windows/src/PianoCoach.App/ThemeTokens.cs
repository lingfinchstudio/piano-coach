using System.Collections.Concurrent;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace PianoCoach.App;

/// <summary>
/// The colour tokens of Theme.xaml (docs/ux.md Visual style) for code: a themed colour in the theme an element really
/// shows (the app's theme setting can differ from the system's), and the score colours, which are the same in every theme.
/// </summary>
internal static class ThemeTokens
{
    // The fixed colours are read once: the keyboard and the score look them up on every draw.
    private static readonly ConcurrentDictionary<string, Color> FixedColors = new();

    /// <summary>The themed colour <paramref name="key"/> (for example "PcSecondaryTextColor") in <paramref name="theme"/>.</summary>
    public static Color Themed(string key, ElementTheme theme)
    {
        // Theme.xaml names the dark theme "Default", the fallback for any theme without its own dictionary.
        var name = theme == ElementTheme.Light ? "Light" : "Default";
        foreach (var dictionary in Application.Current.Resources.MergedDictionaries)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(name, out var themed)
                && ((ResourceDictionary)themed).TryGetValue(key, out var value)
                && value is Color color)
            {
                return color;
            }
        }

        throw new KeyNotFoundException($"Theme.xaml has no {name} colour {key}.");
    }

    /// <summary>A brush of the themed colour <paramref name="key"/> as <paramref name="shownIn"/> shows it now.</summary>
    public static Brush Brush(string key, FrameworkElement shownIn) => new SolidColorBrush(Themed(key, shownIn.ActualTheme));

    /// <summary>A colour that does not change with the theme, such as the score's ink (for example "PcScoreAccentInkColor").</summary>
    public static Color Fixed(string key) => FixedColors.GetOrAdd(key, k => (Color)Application.Current.Resources[k]);
}
