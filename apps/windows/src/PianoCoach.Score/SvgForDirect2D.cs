using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PianoCoach.Score;

/// <summary>
/// Rewrites Verovio SVG into the subset Direct2D (Win2D CanvasSvgDocument) draws:
/// no CSS (<c>stroke:currentColor</c> becomes an inherited stroke attribute), no text, no nested &lt;svg&gt;.
/// Element ids are kept so notes can be highlighted by id.
/// </summary>
public static partial class SvgForDirect2D
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    /// <summary>A drawn page. <paramref name="Measures"/> and <paramref name="MeasureOfNote"/> locate measures for following (R8.11).</summary>
    public sealed record Page(string Svg, double Width, double Height, IReadOnlyList<MeasureBox>? Measures = null, IReadOnlyDictionary<string, int>? MeasureOfNote = null, IReadOnlyList<SystemBox>? Systems = null, IReadOnlyList<NoteHead>? Heads = null);

    /// <summary>Where a note or rest is drawn: the centre of its head (or rest glyph) as fractions of the page (0..1).</summary>
    public sealed record NoteHead(string Id, double X, double Y);

    /// <summary>A drawn measure: its staff lines' box as fractions of the page (0..1), and its system's index on the page.</summary>
    public sealed record MeasureBox(string Id, int System, double Left, double Top, double Right, double Bottom);

    /// <summary>
    /// A drawn system, as fractions of the page height: Top/Bottom is everything drawn for it (slurs, ornaments,
    /// dynamics, ledger lines, pedal marks), never reaching into the neighbouring systems' staves; StaffTop/StaffBottom
    /// are its staff lines. <paramref name="Index"/> is <see cref="MeasureBox.System"/>.
    /// </summary>
    public sealed record SystemBox(int Index, double Top, double Bottom, double StaffTop, double StaffBottom);

    /// <summary>The id of the page's <paramref name="index"/>th system group (<see cref="SystemBox.Index"/>), so a viewer can draw only some systems.</summary>
    public static string SystemId(int index) => $"pc-system-{index.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// The id of the group holding everything drawn on a page. Its fill and stroke are the score's ink, which every
    /// element inherits unless it is coloured (a note's state, a suggested fingering); <see cref="WithInk"/> sets it.
    /// </summary>
    public const string InkId = "pc-ink";

    /// <summary>The ink a normalized page is drawn in until <see cref="WithInk"/> gives it the theme's.</summary>
    public const string DefaultInk = "black";

    // Colours Verovio writes for its default ink; an element drawn in one of them follows the page's ink instead.
    private static readonly HashSet<string> InkValues = new(StringComparer.OrdinalIgnoreCase) { "black", "#000", "#000000", "currentColor" };

    /// <summary>
    /// <paramref name="normalizedSvg"/> (from <see cref="Normalize"/>) drawn in <paramref name="ink"/> (an SVG colour
    /// such as "#D9DCE3"): its notes, staff lines, symbols and figures, on the paper the viewer clears to. Coloured notes
    /// keep their own colour. Only the ink group's opening tag is rewritten, so a long score is not parsed again.
    /// </summary>
    public static string WithInk(string normalizedSvg, string ink)
    {
        ArgumentNullException.ThrowIfNull(normalizedSvg);
        if (!InkColor().IsMatch(ink))
        {
            throw new ArgumentException($"Not an SVG colour: {ink}", nameof(ink));
        }

        var tag = InkTag().Match(normalizedSvg);
        if (!tag.Success)
        {
            throw new FormatException($"Not a normalized page: no {InkId} group.");
        }

        return string.Concat(normalizedSvg.AsSpan(0, tag.Index), InkOpening(ink), normalizedSvg.AsSpan(tag.Index + tag.Length));
    }

    private static string InkOpening(string ink) => $"<g id=\"{InkId}\" fill=\"{ink}\" stroke=\"{ink}\"";

    [GeneratedRegex(@"<g id=""pc-ink"" fill=""[^""]*"" stroke=""[^""]*""")]
    private static partial Regex InkTag();

    [GeneratedRegex("^(#[0-9A-Fa-f]{6}|[a-z]+)$")]
    private static partial Regex InkColor();

    /// <param name="fingering">Draws Verovio's finger numbers (text Direct2D cannot draw) with these digit glyphs.</param>
    public static Page Normalize(string verovioSvg, FingerGlyphs? fingering = null)
    {
        var doc = XDocument.Parse(verovioSvg);
        var root = doc.Root ?? throw new FormatException("Empty SVG.");
        var width = Px(root.Attribute("width"));
        var height = Px(root.Attribute("height"));
        // With svgViewBox=true Verovio writes only a viewBox on the root.
        if ((width <= 0 || height <= 0) && ((string?)root.Attribute("viewBox"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, _, var vw, var vh])
        {
            width = double.Parse(vw, CultureInfo.InvariantCulture);
            height = double.Parse(vh, CultureInfo.InvariantCulture);
        }

        var fingerDefs = fingering is null ? null : DrawFingers(root, fingering);
        foreach (var e in root.Descendants().Where(e => e.Name == Svg + "style" || e.Name == Svg + "desc" || e.Name == Svg + "title" || e.Name == Svg + "text").ToList())
        {
            e.Remove();
        }
        // Verovio hides placeholders (e.g. section milestones drawn as circles) with CSS, which Direct2D ignores.
        foreach (var e in root.Descendants(Svg + "g").Where(IsPlaceholder).ToList())
        {
            e.Remove();
        }

        var inner = root.Elements(Svg + "svg").FirstOrDefault();
        var viewBox = (string?)inner?.Attribute("viewBox") ?? $"0 0 {width.ToString(CultureInfo.InvariantCulture)} {height.ToString(CultureInfo.InvariantCulture)}";
        var (measures, measureOfNote) = Measures(inner ?? root, viewBox);
        var systems = Systems(inner ?? root, viewBox, measures);
        var heads = Heads(inner ?? root, viewBox);
        var k = 0;
        foreach (var system in (inner ?? root).Descendants(Svg + "g").Where(g => HasClass(g, "system")))
        {
            system.SetAttributeValue("id", SystemId(k++));
        }

        var body = new XElement(Svg + "g",
            new XAttribute("id", InkId),
            new XAttribute("fill", DefaultInk),
            new XAttribute("stroke", DefaultInk));
        if (inner is not null)
        {
            body.Add(inner.Nodes());
            inner.Remove();
        }

        // An element Verovio draws in its own black would stay black on the dark theme's near-black paper.
        foreach (var attribute in body.Descendants().Attributes().Where(a => a.Name.LocalName is "fill" or "stroke" or "color" && InkValues.Contains(a.Value)).ToList())
        {
            attribute.Remove();
        }

        var defs = root.Elements(Svg + "defs").ToList();
        foreach (var d in defs)
        {
            d.Remove();
        }

        if (fingerDefs is not null)
        {
            defs.Add(fingerDefs);
        }

        // Relative size: the page scales to whatever viewport it is drawn into (Width/Height keep its aspect).
        var output = new XElement(Svg + "svg",
            new XAttribute("width", "100%"),
            new XAttribute("height", "100%"),
            new XAttribute("viewBox", viewBox),
            new XAttribute(XNamespace.Xmlns + "xlink", "http://www.w3.org/1999/xlink"),
            defs, body);
        // Glyph definitions are filled shapes; give them no stroke so the inherited one does not thicken them.
        foreach (var path in output.Elements(Svg + "defs").Descendants(Svg + "path"))
        {
            path.SetAttributeValue("stroke", "none");
        }

        return new Page(output.ToString(SaveOptions.DisableFormatting), width, height, measures, measureOfNote, systems, heads);
    }

    private static (List<MeasureBox>, Dictionary<string, int>) Measures(XElement scope, string viewBox)
    {
        var vb = viewBox.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        var boxes = new List<MeasureBox>();
        var ofNote = new Dictionary<string, int>();
        if (vb.Length != 4 || vb[2] <= 0 || vb[3] <= 0)
        {
            return (boxes, ofNote);
        }

        var systems = scope.Descendants(Svg + "g").Where(g => HasClass(g, "system")).ToList();
        foreach (var measure in scope.Descendants(Svg + "g").Where(g => HasClass(g, "measure")))
        {
            var id = (string?)measure.Attribute("id");
            var system = measure.Ancestors(Svg + "g").FirstOrDefault(g => HasClass(g, "system"));
            var points = measure.Descendants(Svg + "g").Where(g => HasClass(g, "staff"))
                .SelectMany(staff => staff.Elements(Svg + "path"))
                .SelectMany(path => Points(path, Offset(path)))
                .ToList();
            if (id is null || system is null || points.Count == 0)
            {
                continue;
            }

            foreach (var note in measure.Descendants(Svg + "g").Where(g => HasClass(g, "note")))
            {
                if ((string?)note.Attribute("id") is { } noteId)
                {
                    ofNote[noteId] = boxes.Count;
                }
            }

            boxes.Add(new MeasureBox(
                id,
                systems.IndexOf(system),
                (points.Min(p => p.X) - vb[0]) / vb[2],
                (points.Min(p => p.Y) - vb[1]) / vb[3],
                (points.Max(p => p.X) - vb[0]) / vb[2],
                (points.Max(p => p.Y) - vb[1]) / vb[3]));
        }

        return (boxes, ofNote);
    }

    // A note's head is the first glyph in its <g class="notehead">, a rest's its own glyph; both sit on their origin
    // with their left edge there, about 0.3 em wide.
    private static List<NoteHead> Heads(XElement scope, string viewBox)
    {
        var vb = viewBox.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        var heads = new List<NoteHead>();
        if (vb.Length != 4 || vb[2] <= 0 || vb[3] <= 0)
        {
            return heads;
        }

        foreach (var g in scope.Descendants(Svg + "g").Where(g => HasClass(g, "note") || HasClass(g, "rest")))
        {
            var glyph = HasClass(g, "note")
                ? g.Elements(Svg + "g").FirstOrDefault(h => HasClass(h, "notehead"))?.Descendants(Svg + "use").FirstOrDefault()
                : g.Descendants(Svg + "use").FirstOrDefault();
            if ((string?)g.Attribute("id") is not { } id || glyph is null)
            {
                continue;
            }

            var (x, y) = Offset(glyph);
            var em = 1000 * (ScaleRx().Match((string?)glyph.Attribute("transform") ?? "") is { Success: true } m ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 1);
            heads.Add(new NoteHead(id, (x + (0.15 * em) - vb[0]) / vb[2], (y - vb[1]) / vb[3]));
        }

        return heads;
    }

    private static List<SystemBox> Systems(XElement scope, string viewBox, List<MeasureBox> measures)
    {
        var vb = viewBox.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        var result = new List<SystemBox>();
        if (vb.Length != 4 || vb[3] <= 0)
        {
            return result;
        }

        var staves = measures.GroupBy(m => m.System).OrderBy(g => g.Key)
            .Select(g => (Index: g.Key, Top: g.Min(m => m.Top), Bottom: g.Max(m => m.Bottom))).ToList();
        var systems = scope.Descendants(Svg + "g").Where(g => HasClass(g, "system")).ToList();
        for (var k = 0; k < staves.Count; k++)
        {
            var (index, staffTop, staffBottom) = staves[k];
            double top = staffTop, bottom = staffBottom;
            if (index >= 0 && index < systems.Count)
            {
                foreach (var y in DrawnYs(systems[index]))
                {
                    var f = (y - vb[1]) / vb[3];
                    top = Math.Min(top, f);
                    bottom = Math.Max(bottom, f);
                }
            }
            // Never into the neighbours' staves (a slur's control points can overshoot what is drawn) nor off the page.
            var floor = k > 0 ? staves[k - 1].Bottom : 0;
            var ceiling = k + 1 < staves.Count ? staves[k + 1].Top : 1;
            result.Add(new SystemBox(index, Math.Min(staffTop, Math.Max(top, floor)), Math.Max(staffBottom, Math.Min(bottom, ceiling)), staffTop, staffBottom));
        }

        return result;
    }

    // Vertical positions (viewBox units) of what a system draws: absolute paths (slurs, ties, stems, beams, ledger lines,
    // hairpins), ellipses, rectangles, polygons and glyphs (<use>, whose em is 1000 units scaled by its transform).
    private static IEnumerable<double> DrawnYs(XElement system)
    {
        foreach (var e in system.Descendants())
        {
            var name = e.Name.LocalName;
            if (name == "path" && (string?)e.Attribute("d") is { } d && !RelativeRx().IsMatch(d))
            {
                foreach (var p in Points(e, Offset(e)))
                {
                    yield return p.Y;
                }
            }
            else if (name == "ellipse" || name == "circle")
            {
                var cy = Num(e, "cy") + Offset(e).Y;
                var r = name == "circle" ? Num(e, "r") : Num(e, "ry");
                yield return cy - r;
                yield return cy + r;
            }
            else if (name == "rect")
            {
                var y = Num(e, "y") + Offset(e).Y;
                yield return y;
                yield return y + Num(e, "height");
            }
            else if (name == "polygon" || name == "polyline")
            {
                var numbers = NumberRx().Matches((string?)e.Attribute("points") ?? "").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
                var oy = Offset(e).Y;
                for (var i = 1; i < numbers.Count; i += 2)
                {
                    yield return numbers[i] + oy;
                }
            }
            else if (name == "use")
            {
                var y = Offset(e).Y;
                var em = 1000 * (ScaleRx().Match((string?)e.Attribute("transform") ?? "") is { Success: true } m ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 1);
                // Glyphs sit on their origin: most reach well under an em above it and half an em below.
                yield return y - (0.75 * em);
                yield return y + (0.5 * em);
            }
        }
    }

    private static double Num(XElement e, string attribute) =>
        (string?)e.Attribute(attribute) is { } v && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static bool HasClass(XElement e, string name) =>
        ((string?)e.Attribute("class"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(name) == true;

    // Sum of the translate() transforms on the element and its ancestors (Verovio uses only translations here).
    private static (double X, double Y) Offset(XElement e)
    {
        double x = 0, y = 0;
        foreach (var a in e.AncestorsAndSelf())
        {
            if ((string?)a.Attribute("transform") is { } t && TranslateRx().Match(t) is { Success: true } m)
            {
                x += double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                y += m.Groups[2].Success ? double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            }
        }

        return (x, y);
    }

    private static IEnumerable<(double X, double Y)> Points(XElement path, (double X, double Y) offset)
    {
        var numbers = NumberRx().Matches((string?)path.Attribute("d") ?? "").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        for (var i = 0; i + 1 < numbers.Count; i += 2)
        {
            yield return (numbers[i] + offset.X, numbers[i + 1] + offset.Y);
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"translate\(\s*(-?[\d.]+)(?:[\s,]+(-?[\d.]+))?\s*\)")]
    private static partial System.Text.RegularExpressions.Regex TranslateRx();

    [System.Text.RegularExpressions.GeneratedRegex(@"-?\d+(?:\.\d+)?")]
    private static partial System.Text.RegularExpressions.Regex NumberRx();

    [System.Text.RegularExpressions.GeneratedRegex(@"scale\(\s*(-?[\d.]+)")]
    private static partial System.Text.RegularExpressions.Regex ScaleRx();

    // Relative path commands: their numbers are not positions, so such a path is not measured.
    [System.Text.RegularExpressions.GeneratedRegex(@"[mlhvcsqtaz]")]
    private static partial System.Text.RegularExpressions.Regex RelativeRx();

    private static bool IsPlaceholder(XElement e) =>
        ((string?)e.Attribute("class"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("placeholder") == true;

    private static double Px(XAttribute? a) =>
        a is null ? 0 : double.Parse(((string)a).Replace("px", ""), CultureInfo.InvariantCulture);
}
