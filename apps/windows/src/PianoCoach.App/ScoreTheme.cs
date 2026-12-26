using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace PianoCoach.App;

/// <summary>
/// The score palette of the window's actual theme (<see cref="ScorePalette"/>). The score, its preview and the drill
/// staff draw with Win2D, which ThemeResource does not reach: they read <see cref="Current"/> and redraw on
/// <see cref="Changed"/>. UI thread only.
/// </summary>
internal static class ScoreTheme
{
    private static readonly UISettings Settings = new();
    private static readonly AccessibilitySettings Accessibility = new();

    /// <summary>The palette in use; light until the window applies its theme.</summary>
    public static ScorePalette Current { get; private set; } = ScorePalette.Light;

    /// <summary>Raised with the previous palette when <see cref="Current"/> changes.</summary>
    public static event EventHandler<ScorePalette>? Changed;

    /// <summary>
    /// Keeps <see cref="Current"/> to <paramref name="root"/>'s actual theme: an app or system theme switch, and high
    /// contrast turned on or off or given other colours.
    /// </summary>
    public static void Follow(FrameworkElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.ActualThemeChanged += (_, _) => Update(root.ActualTheme);
        var queue = root.DispatcherQueue;
        // Raised off the UI thread.
        Settings.ColorValuesChanged += (_, _) => queue.TryEnqueue(() => Update(root.ActualTheme));
        Update(root.ActualTheme);
    }

    /// <summary>Takes the palette for <paramref name="actualTheme"/>, or the system's colours in high contrast.</summary>
    public static void Update(ElementTheme actualTheme)
    {
        var next = Accessibility.HighContrast
            ? ScorePalette.HighContrast(
                SystemColor(UIElementType.Window), SystemColor(UIElementType.WindowText), SystemColor(UIElementType.Hotlight), SystemColor(UIElementType.Highlight))
            : actualTheme == ElementTheme.Dark ? ScorePalette.Dark : ScorePalette.Light;
        if (next == Current)
        {
            return;
        }

        var previous = Current;
        Current = next;
        AppLog.Current.Info($"Score palette: {next.Name}");
        Changed?.Invoke(null, previous);
    }

    /// <summary>The colour with <paramref name="alpha"/>.</summary>
    public static Color ToColor(this Rgb rgb, byte alpha = 0xFF) => Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);

    /// <summary>A score colour drawn in <paramref name="from"/> as the same role in <paramref name="to"/>, alpha kept.</summary>
    public static Color Remap(Color color, ScorePalette from, ScorePalette to)
    {
        ArgumentNullException.ThrowIfNull(from);
        return from.Remap(new Rgb(color.R, color.G, color.B), to).ToColor(color.A);
    }

    private static Rgb SystemColor(UIElementType type)
    {
        var c = Settings.UIElementColor(type);
        return new Rgb(c.R, c.G, c.B);
    }
}
