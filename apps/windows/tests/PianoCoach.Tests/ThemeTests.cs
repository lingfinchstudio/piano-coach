using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PianoCoach.Tests;

/// <summary>
/// The colour tokens in Theme.xaml (docs/ux.md Visual style): every text token stays readable (WCAG AA, 4.5:1)
/// on the page, card and raised-card backgrounds in light and dark, and score ink stays readable on the score paper.
/// </summary>
public partial class ThemeTests
{
    private const double MinimumContrast = 4.5;
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] Backgrounds = ["PcBgColor", "PcSurfaceColor", "PcSurface2Color"];
    private static readonly string[] Themes = ["Light", "Default", "HighContrast"];

    private static readonly string ThemeFile = Path.Combine(
        Path.GetDirectoryName(FixtureTests.FixturesDir)!, "apps", "windows", "src", "PianoCoach.App", "Theme.xaml");

    private static XElement Root => XDocument.Load(ThemeFile).Root!;

    [Theory]
    [InlineData("Light")]
    [InlineData("Default")]
    public void TextTokensReachAaContrastOnEveryBackground(string theme)
    {
        var colors = ThemeColors(theme);
        var textTokens = colors.Keys.Where(k => k.EndsWith("TextColor", StringComparison.Ordinal)).ToList();
        Assert.Contains("PcTextColor", textTokens);
        Assert.Contains("PcSecondaryTextColor", textTokens);
        Assert.Contains("PcFaintTextColor", textTokens);

        var failures = from text in textTokens
                       from background in Backgrounds
                       let ratio = Contrast(colors[text], colors[background])
                       where ratio < MinimumContrast
                       select $"{text} on {background}: {ratio:0.00}";
        Assert.Empty(failures);
    }

    [Fact]
    public void LightAndDarkDefineTheSameTokens()
    {
        Assert.Equal(ThemeColors("Light").Keys.Order(), ThemeColors("Default").Keys.Order());
    }

    /// <summary>
    /// UX-1 (#475): the state colours (expected, correct, wrong, early or late) are also state labels and text, so each
    /// reaches 4.5:1 on the page, card, raised-card and score backgrounds in light and dark.
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Default")]
    public void StateColoursReachAaContrastAsText(string theme)
    {
        var colors = ThemeColors(theme);
        string[] states = ["PcAccentColor", "PcOkColor", "PcErrColor", "PcTimingColor"];
        var failures = from state in states
                       from background in Backgrounds.Append("PcScoreSurfaceColor")
                       let ratio = Contrast(colors[state], colors[background])
                       where ratio < MinimumContrast
                       select $"{state} on {background}: {ratio:0.00}";
        Assert.Empty(failures);
    }

    /// <summary>
    /// UX-6 (#477, docs/ux.md "Library (layout)"): a selected level or filter and an active filter chip are a standard
    /// accent fill with text on accent, both from the tokens. The fill stands out from every background (3:1, non-text)
    /// and its text reads on it (4.5:1) in light and dark; high contrast keeps the system highlight (no override).
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Default")]
    public void SelectedStateStandsOutInLightAndDark(string theme)
    {
        var dictionary = ThemeDictionary(theme).Elements(XmlnsDefault + "SolidColorBrush")
            .ToDictionary(e => (string)e.Attribute(X + "Key")!, e => (string)e.Attribute("Color")!);
        Assert.Equal("{StaticResource PcAccentColor}", dictionary["AccentFillColorDefaultBrush"]);
        Assert.Equal("{StaticResource PcOnAccentColor}", dictionary["TextOnAccentFillColorPrimaryBrush"]);

        var colors = ThemeColors(theme);
        const double NonTextContrast = 3.0;
        var failures = Backgrounds
            .Select(background => (background, ratio: Contrast(colors["PcAccentColor"], colors[background])))
            .Where(p => p.ratio < NonTextContrast)
            .Select(p => $"accent fill on {p.background}: {p.ratio:0.00}")
            .ToList();
        var text = Contrast(colors["PcOnAccentColor"], colors["PcAccentColor"]);
        if (text < MinimumContrast)
        {
            failures.Add($"text on accent: {text:0.00}");
        }

        Assert.Empty(failures);
        var highContrast = ThemeBrushes("HighContrast");
        Assert.DoesNotContain("AccentFillColorDefaultBrush", highContrast);
        Assert.DoesNotContain("TextOnAccentFillColorPrimaryBrush", highContrast);
    }

    /// <summary>The score paper follows the theme (white in light, near-black in dark); its ink reads on it in each.</summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Default")]
    public void ScoreInkReachesAaContrastOnScorePaper(string theme)
    {
        var colors = ThemeColors(theme);
        var inks = colors.Keys.Where(k => k.StartsWith("PcScore", StringComparison.Ordinal) && k.EndsWith("InkColor", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, inks.Count);

        var failures = from ink in inks
                       let ratio = Contrast(colors[ink], colors["PcScoreSurfaceColor"])
                       where ratio < MinimumContrast
                       select $"{ink}: {ratio:0.00}";
        Assert.Empty(failures);
    }

    /// <summary>
    /// The exact pairs a code-built row shows: each text style's brush, resolved in the same theme as the background
    /// it sits on. Light secondary text on a dark card (a row built before a theme switch) measured 2.75:1.
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Default")]
    public void CodeTextStylesReachAaContrastInTheirTheme(string theme)
    {
        var colors = ThemeColors(theme);
        var textStyles = Styles().Where(s => s.Target is "TextBlock" or "FontIcon").ToList();
        Assert.Contains(textStyles, s => s.Key == "PcSecondaryText");

        var failures = from style in textStyles
                       let text = colors[BrushColor(theme, style.Brushes["Foreground"])]
                       from background in Backgrounds
                       let ratio = Contrast(text, colors[background])
                       where ratio < MinimumContrast
                       select $"{style.Key} on {background}: {ratio:0.00}";
        Assert.Empty(failures);
    }

    /// <summary>
    /// Code-built rows take their themed brushes from styles whose setters are ThemeResource references defined in
    /// light, dark and high contrast, so rows already built follow a theme switch and the system's high-contrast colours.
    /// </summary>
    [Fact]
    public void CodeStylesFollowTheThemeAndHighContrast()
    {
        var styles = Styles().ToList();
        Assert.NotEmpty(styles);
        var themes = Themes.ToDictionary(t => t, ThemeBrushes);
        var missing = from style in styles
                      from brush in style.Brushes
                      from theme in themes
                      where brush.Value is null || !theme.Value.Contains(brush.Value)
                      select $"{style.Key}.{brush.Key} in {theme.Key}: {brush.Value ?? "not a ThemeResource"}";
        Assert.Empty(missing);
    }

    /// <summary>
    /// High contrast defines every Pc brush of the light theme from the user's system colours: text on the window
    /// colour, backgrounds the window colour, never one of the app's own colours.
    /// </summary>
    [Fact]
    public void HighContrastMapsEveryBrushToSystemColours()
    {
        var light = ThemeDictionary("Light").Elements(XmlnsDefault + "SolidColorBrush")
            .Select(e => (string)e.Attribute(X + "Key")!)
            .Where(k => k.StartsWith("Pc", StringComparison.Ordinal))
            .ToList();
        var highContrast = ThemeDictionary("HighContrast").Elements(XmlnsDefault + "SolidColorBrush").ToDictionary(
            e => (string)e.Attribute(X + "Key")!,
            e => SystemColor().Match((string)e.Attribute("Color")!) is { Success: true } m ? m.Groups["name"].Value : null);
        Assert.Empty(ThemeDictionary("HighContrast").Elements(XmlnsDefault + "Color"));

        string[] textColors = ["WindowText", "GrayText", "Hotlight"];
        var wrong = from key in light
                    let system = highContrast.GetValueOrDefault(key)
                    let isText = key.EndsWith("TextBrush", StringComparison.Ordinal)
                    let isBackground = key is "PcBgBrush" or "PcSurfaceBrush" or "PcSurface2Brush"
                    where system is null
                        || (isText && !textColors.Contains(system))
                        || (isBackground && system != "Window")
                    select $"{key}: {system ?? "not a system colour"}";
        Assert.Empty(wrong);
    }

    /// <summary>Code reaches themed colours only through the styles: a brush made from a themed colour keeps its theme.</summary>
    [Fact]
    public void CodeNamesNoThemedColourOrBrush()
    {
        var themed = ThemeBrushes("Light").Concat(ThemeColors("Light").Keys).ToHashSet();
        var appDir = Path.GetDirectoryName(ThemeFile)!;
        var uses = Directory.EnumerateFiles(appDir, "*.cs")
            .SelectMany(file => QuotedName().Matches(File.ReadAllText(file))
                .Select(m => m.Groups["name"].Value)
                .Where(themed.Contains)
                .Select(name => $"{Path.GetFileName(file)}: {name}"))
            .ToList();
        Assert.Empty(uses);
    }

    private sealed record ThemeStyle(string Key, string Target, Dictionary<string, string?> Brushes);

    /// <summary>The Pc styles' brush setters: property to the ThemeResource key, or null for any other value.</summary>
    private static IEnumerable<ThemeStyle> Styles() =>
        Root.Elements(XmlnsDefault + "Style")
            .Where(s => s.Elements(XmlnsDefault + "Setter").Any(IsBrushSetter) && ((string)s.Attribute(X + "Key")!).StartsWith("Pc", StringComparison.Ordinal))
            .Select(s => new ThemeStyle(
                (string)s.Attribute(X + "Key")!,
                (string)s.Attribute("TargetType")!,
                s.Elements(XmlnsDefault + "Setter").Where(IsBrushSetter).ToDictionary(
                    e => (string)e.Attribute("Property")!,
                    e => ThemeResource().Match((string)e.Attribute("Value")!) is { Success: true } m ? m.Groups["key"].Value : null)));

    private static bool IsBrushSetter(XElement setter) =>
        (string?)setter.Attribute("Property") is "Foreground" or "Background" or "BorderBrush" or "Fill" or "Stroke";

    private static HashSet<string> ThemeBrushes(string theme) =>
        ThemeDictionary(theme).Elements(XmlnsDefault + "SolidColorBrush").Select(e => (string)e.Attribute(X + "Key")!).ToHashSet();

    /// <summary>The colour token a theme's brush is made of.</summary>
    private static string BrushColor(string theme, string? brush) =>
        StaticResource().Match((string)ThemeDictionary(theme).Elements(XmlnsDefault + "SolidColorBrush")
            .Single(e => (string)e.Attribute(X + "Key")! == brush).Attribute("Color")!).Groups["key"].Value;

    private static XElement ThemeDictionary(string theme) =>
        Root.Descendants(XmlnsDefault + "ResourceDictionary").Single(d => (string?)d.Attribute(X + "Key") == theme);

    [GeneratedRegex(@"^\{ThemeResource (?<key>\w+)\}$")]
    private static partial Regex ThemeResource();

    [GeneratedRegex(@"^\{ThemeResource SystemColor(?<name>\w+)Color\}$")]
    private static partial Regex SystemColor();

    [GeneratedRegex(@"^\{StaticResource (?<key>\w+)\}$")]
    private static partial Regex StaticResource();

    [GeneratedRegex(@"""(?<name>Pc\w+)""")]
    private static partial Regex QuotedName();

    private static XNamespace XmlnsDefault => Root.GetDefaultNamespace();

    private static Dictionary<string, (double R, double G, double B)> ThemeColors(string theme)
    {
        return ThemeDictionary(theme).Elements(XmlnsDefault + "Color").ToDictionary(e => (string)e.Attribute(X + "Key")!, e => Parse(e.Value));
    }

    private static (double R, double G, double B) Parse(string hex)
    {
        var digits = hex.Trim().TrimStart('#');
        var rgb = digits.Length == 8 ? digits[2..] : digits;
        double Channel(int i) => int.Parse(rgb.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        return (Channel(0), Channel(1), Channel(2));
    }

    /// <summary>WCAG 2.x contrast ratio from relative luminance.</summary>
    private static double Contrast((double R, double G, double B) a, (double R, double G, double B) b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance((double R, double G, double B) c)
    {
        static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }
}
