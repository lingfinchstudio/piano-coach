using System.Globalization;
using System.Xml.Linq;

namespace PianoCoach.Tests;

/// <summary>
/// The colour tokens in Theme.xaml (docs/ux.md Visual style): every text token stays readable (WCAG AA, 4.5:1)
/// on the page, card and raised-card backgrounds in light and dark, and score ink stays readable on the score paper.
/// </summary>
public class ThemeTests
{
    private const double MinimumContrast = 4.5;
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] Backgrounds = ["PcBgColor", "PcSurfaceColor", "PcSurface2Color"];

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

    [Fact]
    public void ScoreInkReachesAaContrastOnScorePaper()
    {
        var colors = Root.Elements(XmlnsDefault + "Color").ToDictionary(e => (string)e.Attribute(X + "Key")!, e => Parse(e.Value));
        var inks = colors.Keys.Where(k => k.EndsWith("InkColor", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(inks);

        var failures = from ink in inks
                       let ratio = Contrast(colors[ink], colors["PcScoreSurfaceColor"])
                       where ratio < MinimumContrast
                       select $"{ink}: {ratio:0.00}";
        Assert.Empty(failures);
    }

    private static XNamespace XmlnsDefault => Root.GetDefaultNamespace();

    private static Dictionary<string, (double R, double G, double B)> ThemeColors(string theme)
    {
        var dictionary = Root.Descendants(XmlnsDefault + "ResourceDictionary")
            .Single(d => (string?)d.Attribute(X + "Key") == theme);
        return dictionary.Elements(XmlnsDefault + "Color").ToDictionary(e => (string)e.Attribute(X + "Key")!, e => Parse(e.Value));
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
