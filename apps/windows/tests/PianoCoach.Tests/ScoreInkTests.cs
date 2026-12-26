using System.Xml.Linq;
using PianoCoach.App;
using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>
/// A normalized page draws everything Verovio inks in one group whose fill and stroke the theme sets (UX-0bW): light
/// notes on the dark paper, nothing left in Verovio's own black, and a note's state colour still its own.
/// </summary>
public class ScoreInkTests
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private static readonly string[] VerovioBlack = ["black", "#000", "#000000", "currentcolor"];

    public static TheoryData<string> Fixtures => new() { "fur-elise.page1.svg", "twinkle.page1.svg" };

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, "verovio", name));

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void APageIsInkedByOneGroupAndNothingElseIsBlack(string fixture)
    {
        var root = XDocument.Parse(SvgForDirect2D.Normalize(Fixture(fixture)).Svg).Root!;
        var ink = Assert.Single(root.Descendants(Svg + "g"), g => (string?)g.Attribute("id") == SvgForDirect2D.InkId);
        Assert.Same(root, ink.Parent);
        Assert.Equal(SvgForDirect2D.DefaultInk, (string?)ink.Attribute("fill"));
        Assert.Equal(SvgForDirect2D.DefaultInk, (string?)ink.Attribute("stroke"));
        Assert.Contains(ink.Descendants(), e => HasClass(e, "note"));

        var black = root.Descendants().Where(e => e != ink)
            .SelectMany(e => e.Attributes().Where(a => a.Name.LocalName is "fill" or "stroke" or "color"))
            .Where(a => VerovioBlack.Contains(a.Value.ToLowerInvariant()))
            .Select(a => $"{a.Parent!.Name.LocalName}#{(string?)a.Parent.Attribute("id")} {a.Name}={a.Value}")
            .ToList();
        Assert.Empty(black);
    }

    [Fact]
    public void VerovioBlackOnAnElementFollowsTheInk()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="1800px" height="900px">
              <svg class="definition-scale" color="black" viewBox="0 0 18000 9000">
                <g id="n1" class="note" fill="#000"><path d="M1 1 L1 9" stroke="currentColor"/></g>
                <g id="n2" class="note" fill="#2F5BD3"><path d="M2 1 L2 9" stroke="none"/></g>
              </svg>
            </svg>
            """;
        var root = XDocument.Parse(SvgForDirect2D.WithInk(SvgForDirect2D.Normalize(svg).Svg, ScorePalette.Dark.Ink.Hex)).Root!;
        var note = root.Descendants(Svg + "g").Single(g => (string?)g.Attribute("id") == "n1");
        Assert.Null(note.Attribute("fill"));
        Assert.Null(note.Element(Svg + "path")!.Attribute("stroke"));
        var coloured = root.Descendants(Svg + "g").Single(g => (string?)g.Attribute("id") == "n2");
        Assert.Equal("#2F5BD3", (string?)coloured.Attribute("fill"));
        Assert.Equal("none", (string?)coloured.Element(Svg + "path")!.Attribute("stroke"));
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void WithInkColoursTheInkGroupOnly(string fixture)
    {
        var page = SvgForDirect2D.Normalize(Fixture(fixture)).Svg;
        var dark = SvgForDirect2D.WithInk(page, ScorePalette.Dark.Ink.Hex);
        var ink = InkGroup(dark);
        Assert.Equal("#D9DCE3", (string?)ink.Attribute("fill"));
        Assert.Equal("#D9DCE3", (string?)ink.Attribute("stroke"));

        // Back to light: the same page apart from the ink group's colour.
        var light = SvgForDirect2D.WithInk(dark, ScorePalette.Light.Ink.Hex);
        Assert.Equal("#16181D", (string?)InkGroup(light).Attribute("fill"));
        Assert.Equal(SvgForDirect2D.WithInk(page, ScorePalette.Light.Ink.Hex), light);
        Assert.Equal(page.Length + (2 * ("#16181D".Length - SvgForDirect2D.DefaultInk.Length)), light.Length);
        Assert.Equal(XDocument.Parse(page).Descendants().Count(), XDocument.Parse(light).Descendants().Count());
    }

    [Fact]
    public void WithInkRefusesAnUnnormalizedPageOrABadColour()
    {
        var page = SvgForDirect2D.Normalize(Fixture("twinkle.page1.svg")).Svg;
        Assert.Throws<FormatException>(() => SvgForDirect2D.WithInk(Fixture("twinkle.page1.svg"), "#D9DCE3"));
        Assert.Throws<ArgumentException>(() => SvgForDirect2D.WithInk(page, "\" onload=\"x"));
        Assert.Throws<ArgumentException>(() => SvgForDirect2D.WithInk(page, "#D9DC"));
    }

    private static XElement InkGroup(string svg) =>
        XDocument.Parse(svg).Root!.Elements(Svg + "g").Single(g => (string?)g.Attribute("id") == SvgForDirect2D.InkId);

    private static bool HasClass(XElement e, string name) =>
        ((string?)e.Attribute("class"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(name) == true;
}
