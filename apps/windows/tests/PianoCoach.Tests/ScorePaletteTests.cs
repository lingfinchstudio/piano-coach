using System.Xml.Linq;
using PianoCoach.App;

namespace PianoCoach.Tests;

/// <summary>
/// The score's colours (docs/ux.md Visual style, UX-0bW): near-black paper with light notes in dark, every note state
/// readable on it and on the current-measure and hotspot tints, the states told apart, high contrast from the system's
/// colours, a live switch keeping each note's state, and Theme.xaml's PcScore colours the same values.
/// </summary>
public class ScorePaletteTests
{
    private const double MinimumContrast = 4.5;

    // WCAG 1.4.11: a graphic mark (a coloured note head) against its background.
    private const double MinimumMarkContrast = 3;

    // CIE76 colour difference two state colours keep at least, so a note's state is told apart at a glance.
    private const double MinimumDifference = 20;

    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly string ThemeFile = Path.Combine(
        Path.GetDirectoryName(FixtureTests.FixturesDir)!, "apps", "windows", "src", "PianoCoach.App", "Theme.xaml");

    private static readonly ScoreRole[] Drawn = [ScoreRole.Ink, ScoreRole.SecondaryInk, .. ScorePalette.States];

    [Fact]
    public void DarkPaperIsNearBlackWithLightNotes()
    {
        var dark = ScorePalette.Dark;
        Assert.True(dark.Paper.Luminance < 0.02, $"paper {dark.Paper} is not near-black");
        Assert.True(dark.Ink.Luminance > 0.5, $"ink {dark.Ink} is not light");
        Assert.Equal(Rgb.Parse("#FFFFFF"), ScorePalette.Light.Paper);
        Assert.Equal(Rgb.Parse("#16181D"), ScorePalette.Light.Ink);
    }

    /// <summary>The ink and every note state on the dark paper, the current measure's tint and the hotspot tint.</summary>
    [Fact]
    public void EveryDarkScoreColourReachesAaOnPaperAndTints()
    {
        var dark = ScorePalette.Dark;
        var backgrounds = new Dictionary<string, Rgb>
        {
            ["paper"] = dark.Paper,
            ["current measure"] = dark.Accent.Over(dark.Paper, dark.MeasureAlpha),
            ["hotspot"] = dark.Timing.Over(dark.Paper, dark.TintAlpha),
        };
        var failures = from role in Drawn
                       from background in backgrounds
                       let ratio = Rgb.Contrast(dark[role], background.Value)
                       where ratio < MinimumContrast
                       select $"{role} {dark[role]} on {background.Key} {background.Value}: {ratio:0.00}";
        Assert.Empty(failures);
    }

    /// <summary>Light: the ink, secondary ink and every note state reach AA on white (UX-1: ok and timing darkened from 4.37:1 and 2.93:1).</summary>
    [Fact]
    public void LightInkAndTextStatesReachAaOnPaper()
    {
        var light = ScorePalette.Light;
        var failures = from role in Drawn
                       let ratio = Rgb.Contrast(light[role], light.Paper)
                       where ratio < MinimumContrast
                       select $"{role} {light[role]}: {ratio:0.00}";
        Assert.Empty(failures);
    }

    /// <summary>
    /// UX-1 (#475): a note state colour is a graphic mark, at least 3:1 against the score paper and the current-measure
    /// tint, and as a state label or text at least 4.5:1 on the paper, in light and dark. High contrast takes the system
    /// colours and words (<see cref="HighContrastTakesTheSystemColours"/>).
    /// </summary>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void EveryStateColourReachesMarkAndTextContrast(string theme)
    {
        var palette = theme == "dark" ? ScorePalette.Dark : ScorePalette.Light;
        var marks = new Dictionary<string, Rgb>
        {
            ["paper"] = palette.Paper,
            ["current measure"] = palette.Accent.Over(palette.Paper, palette.MeasureAlpha),
        };
        var failures = (from role in ScorePalette.States
                        from background in marks
                        let ratio = Rgb.Contrast(palette[role], background.Value)
                        where ratio < MinimumMarkContrast
                        select $"{role} {palette[role]} as a mark on {background.Key}: {ratio:0.00}")
            .Concat(from role in ScorePalette.States
                    let ratio = Rgb.Contrast(palette[role], palette.Paper)
                    where ratio < MinimumContrast
                    select $"{role} {palette[role]} as text on paper: {ratio:0.00}");
        Assert.Empty(failures);
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void NoteStatesAreToldApartFromTheInkAndEachOther(string theme)
    {
        var palette = theme == "dark" ? ScorePalette.Dark : ScorePalette.Light;
        ScoreRole[] roles = [ScoreRole.Ink, .. ScorePalette.States];
        var close = from a in roles
                    from b in roles
                    where a < b
                    let difference = DeltaE(palette[a], palette[b])
                    where difference < MinimumDifference
                    select $"{a} {palette[a]} and {b} {palette[b]}: {difference:0.0}";
        Assert.Empty(close);
    }

    [Fact]
    public void HighContrastTakesTheSystemColours()
    {
        var (window, text, hotlight, highlight) = (Rgb.Parse("#000000"), Rgb.Parse("#FFFFFF"), Rgb.Parse("#FFFF00"), Rgb.Parse("#1AEBFF"));
        var hc = ScorePalette.HighContrast(window, text, hotlight, highlight);
        Assert.Equal(window, hc.Paper);
        Assert.Equal(text, hc.Ink);
        Assert.Equal(text, hc.SecondaryInk);
        Assert.Equal(hotlight, hc.Accent);
        Assert.All([hc.Ok, hc.Err, hc.Timing], c => Assert.Equal(highlight, c));
        Assert.NotEqual(ScorePalette.Light, hc);
        Assert.NotEqual(ScorePalette.Dark, hc);
    }

    /// <summary>The colour each note state is drawn in, in the light and dark themes.</summary>
    [Theory]
    [InlineData("Expected", "Accent")]
    [InlineData("Selected", "Accent")]
    [InlineData("Played", "Ok")]
    [InlineData("Wrong", "Err")]
    [InlineData("Timing", "Timing")]
    [InlineData("Demo", "Timing")]
    [InlineData("Flagged", "Timing")]
    public void EachNoteStateHasItsRoleColour(string stateName, string roleName)
    {
        var (state, role) = (Enum.Parse<NoteState>(stateName), Enum.Parse<ScoreRole>(roleName));
        Assert.Equal(role, ScorePalette.RoleFor(state));
        Assert.Equal(ScorePalette.Light[role], ScorePalette.Light[state]);
        Assert.Equal(ScorePalette.Dark[role], ScorePalette.Dark[state]);
    }

    /// <summary>
    /// A theme switch through high contrast keeps every note's state (#475 R1): the states are kept by id, not read
    /// back from colours, so high contrast's shared system colours (equal hotlight and highlight included) lose none.
    /// </summary>
    [Theory]
    [MemberData(nameof(HighContrastRoundTrips))]
    public void ASwitchThroughHighContrastKeepsEveryState(string from, string to, string hotlight, string highlight)
    {
        var hc = ScorePalette.HighContrast(Rgb.Parse("#000000"), Rgb.Parse("#FFFFFF"), Rgb.Parse(hotlight), Rgb.Parse(highlight));
        var all = Enum.GetValues<NoteState>().ToDictionary(s => $"note-{s}", s => s);
        var notes = new NoteStates();
        Assert.Equal(all.Count, notes.Set(all).Count);

        foreach (var palette in new[] { Palette(from), hc, Palette(to) })
        {
            Assert.Equal(all, notes.States);
            foreach (var (id, state) in all)
            {
                Assert.Equal(palette[ScorePalette.RoleFor(state)], notes.ColorOf(id, palette));
            }
        }

        var end = Palette(to);
        Assert.Equal(end.Accent, notes.ColorOf("note-Expected", end));
        Assert.Equal(end.Ok, notes.ColorOf("note-Played", end));
        Assert.Equal(end.Err, notes.ColorOf("note-Wrong", end));
        Assert.Equal(end.Timing, notes.ColorOf("note-Timing", end));
        Assert.Equal(end.Timing, notes.ColorOf("note-Demo", end));
        Assert.Null(notes.ColorOf("not-coloured", end));
    }

    public static TheoryData<string, string, string, string> HighContrastRoundTrips()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var (from, to) in new[] { ("light", "dark"), ("dark", "light") })
        {
            data.Add(from, to, "#FFFF00", "#1AEBFF"); // distinct system colours
            data.Add(from, to, "#1AEBFF", "#1AEBFF"); // hotlight equal to highlight
            data.Add(from, to, "#FFFFFF", "#FFFFFF"); // every state the window text's colour
        }

        return data;
    }

    [Fact]
    public void SettingStatesReportsOnlyTheNotesThatChange()
    {
        var notes = new NoteStates();
        notes.Set(new Dictionary<string, NoteState> { ["a"] = NoteState.Expected, ["b"] = NoteState.Wrong });
        var changed = notes.Set(new Dictionary<string, NoteState> { ["a"] = NoteState.Expected, ["b"] = NoteState.Played, ["c"] = NoteState.Demo });
        Assert.Equal(["b", "c"], changed.Order(StringComparer.Ordinal));
        Assert.Equal(["a", "b", "c"], notes.Set(new Dictionary<string, NoteState>()).Order(StringComparer.Ordinal));
        Assert.Equal(0, notes.Count);
    }

    /// <summary>The score views keep note states, never colours to read a state back from.</summary>
    [Theory]
    [InlineData("ScoreView.cs", "NoteStates")]
    [InlineData("DrillStaff.cs", "NoteState? _tint")]
    public void ScoreViewsKeepStatesNotColours(string file, string kept)
    {
        var appDir = Path.GetDirectoryName(ThemeFile)!;
        var source = File.ReadAllText(Path.Combine(appDir, file));
        Assert.Contains(kept, source, StringComparison.Ordinal);
        Assert.DoesNotContain("Dictionary<string, Color>", source, StringComparison.Ordinal);
        foreach (var path in Directory.GetFiles(appDir, "*.cs"))
        {
            Assert.DoesNotMatch(@"\bRemap\(|\bRoleOf\(", File.ReadAllText(path));
        }
    }

    /// <summary>XAML on the score paper (the drill card) takes the same colours as the Win2D drawing.</summary>
    [Theory]
    [InlineData("Light", "light")]
    [InlineData("Default", "dark")]
    public void ThemeXamlScoreColoursAreThePalette(string dictionary, string theme)
    {
        var palette = Palette(theme);
        var colors = ThemeDictionary(dictionary).Elements(ThemeNamespace + "Color")
            .ToDictionary(e => (string)e.Attribute(X + "Key")!, e => Rgb.Parse(e.Value));
        Assert.Equal(palette.Paper, colors["PcScoreSurfaceColor"]);
        Assert.Equal(palette.Ink, colors["PcScoreInkColor"]);
        Assert.Equal(palette.SecondaryInk, colors["PcScoreSecondaryInkColor"]);
        Assert.Equal(palette.Accent, colors["PcScoreAccentInkColor"]);
        Assert.Equal(palette.Err, colors["PcScoreErrInkColor"]);
        // The states are the theme's ok, err and timing tokens (docs/ux.md), and the accent its accent.
        Assert.Equal(palette.Accent, colors["PcAccentColor"]);
        Assert.Equal(palette.Ok, colors["PcOkColor"]);
        Assert.Equal(palette.Err, colors["PcErrColor"]);
        Assert.Equal(palette.Timing, colors["PcTimingColor"]);
    }

    [Fact]
    public void ColoursParseAndPrintAsSvgTakesThem()
    {
        Assert.Equal("#D9DCE3", Rgb.Parse("#d9dce3").Hex);
        Assert.Equal(Rgb.Parse("#7C9CF5"), Rgb.Parse("#FF7C9CF5"));
        Assert.Throws<FormatException>(() => Rgb.Parse("black"));
        Assert.Equal(21, Rgb.Contrast(Rgb.Parse("#000000"), Rgb.Parse("#FFFFFF")), 2);
        Assert.Equal(Rgb.Parse("#808080"), Rgb.Parse("#FFFFFF").Over(Rgb.Parse("#000000"), 0x80));
    }

    private static ScorePalette Palette(string theme) => theme == "dark" ? ScorePalette.Dark : ScorePalette.Light;

    private static XNamespace ThemeNamespace => XDocument.Load(ThemeFile).Root!.GetDefaultNamespace();

    private static XElement ThemeDictionary(string key) =>
        XDocument.Load(ThemeFile).Root!.Descendants(ThemeNamespace + "ResourceDictionary").Single(d => (string?)d.Attribute(X + "Key") == key);

    /// <summary>CIE76 difference in CIELAB (D65).</summary>
    private static double DeltaE(Rgb a, Rgb b)
    {
        var (la, aa, ba) = Lab(a);
        var (lb, ab, bb) = Lab(b);
        return Math.Sqrt(((la - lb) * (la - lb)) + ((aa - ab) * (aa - ab)) + ((ba - bb) * (ba - bb)));
    }

    private static (double L, double A, double B) Lab(Rgb c)
    {
        static double Linear(byte channel)
        {
            var v = channel / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : ((24389.0 / 27 * t) + 16) / 116;

        var (r, g, b) = (Linear(c.R), Linear(c.G), Linear(c.B));
        var x = ((0.4124 * r) + (0.3576 * g) + (0.1805 * b)) / 0.95047;
        var y = (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
        var z = ((0.0193 * r) + (0.1192 * g) + (0.9505 * b)) / 1.08883;
        var (fx, fy, fz) = (F(x), F(y), F(z));
        return ((116 * fy) - 16, 500 * (fx - fy), 200 * (fy - fz));
    }
}
