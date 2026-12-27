namespace PianoCoach.Score;

/// <summary>
/// Finds the drawn measure under a point of a page (docs/ux.md Section: tap, drag and handles on the score). Points and
/// boxes are fractions of the page (x of its width, y of its height), as in <see cref="SvgForDirect2D.MeasureBox"/>.
/// </summary>
public static class MeasureHit
{
    /// <summary>
    /// The measure at (<paramref name="x"/>, <paramref name="y"/>): the one whose system band and width hold it. With
    /// <paramref name="nearest"/> (a drag in progress) a point between measures or systems takes the closest one; without
    /// it a point outside every system, or left or right of its measures, is no measure.
    /// </summary>
    public static SvgForDirect2D.MeasureBox? At(SvgForDirect2D.Page page, double x, double y, bool nearest)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Measures is not { Count: > 0 } measures)
        {
            return null;
        }

        var bands = measures.GroupBy(m => m.System).Select(g =>
        {
            var system = page.Systems?.FirstOrDefault(s => s.Index == g.Key);
            var top = system?.Top ?? g.Min(m => m.Top);
            var bottom = system?.Bottom ?? g.Max(m => m.Bottom);
            return (Measures: g.ToList(), Top: top, Bottom: bottom);
        }).ToList();
        var hit = bands.FirstOrDefault(b => y >= b.Top && y <= b.Bottom);
        if (hit.Measures is null)
        {
            if (!nearest)
            {
                return null;
            }

            hit = bands.MinBy(b => y < b.Top ? b.Top - y : y - b.Bottom);
        }

        var inside = hit.Measures.FirstOrDefault(m => x >= m.Left && x <= m.Right);
        if (inside is not null || !nearest)
        {
            return inside;
        }

        return hit.Measures.MinBy(m => x < m.Left ? m.Left - x : x - m.Right);
    }

    /// <summary>
    /// The note whose head is under a click or tap at (<paramref name="x"/>, <paramref name="y"/>) (page fractions) on a
    /// page drawn <paramref name="width"/> by <paramref name="height"/> view pixels: the nearest head within about one
    /// staff space (1.5% of the drawn width, at least 10). Farther away the point is the measure's, so it selects the
    /// section (docs/ux.md Section) rather than the note (fingering, quick fix).
    /// </summary>
    public static string? NoteAt(SvgForDirect2D.Page page, double x, double y, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(page);
        var reach = NoteReach(width);
        return (page.Heads ?? [])
            .Select(n => (n.Id, Distance: Math.Sqrt(Math.Pow((n.X - x) * width, 2) + Math.Pow((n.Y - y) * height, 2))))
            .Where(n => n.Distance <= reach)
            .OrderBy(n => n.Distance)
            .Select(n => n.Id)
            .FirstOrDefault();
    }

    /// <summary>How near (view pixels) a click must be to a notehead to pick the note, on a page drawn <paramref name="width"/> wide.</summary>
    public static double NoteReach(double width) => Math.Max(10, 0.015 * width);

    /// <summary>
    /// Which handle of a drawn section a point grabs: within <paramref name="tolerance"/> of the start (A) line at the
    /// left of the first measure or the end (B) line at the right of the last one, the nearer if both. Every value is in
    /// the same units (view pixels); a missing line grabs nothing.
    /// </summary>
    public static SectionHandle HandleAt(double x, double y, HandleLine? start, HandleLine? end, double tolerance)
    {
        var toStart = Distance(start);
        var toEnd = Distance(end);
        if (toStart > tolerance && toEnd > tolerance)
        {
            return SectionHandle.None;
        }

        return toEnd < toStart ? SectionHandle.End : SectionHandle.Start;

        double Distance(HandleLine? line) =>
            line is { } l && y >= l.Top - tolerance && y <= l.Bottom + tolerance ? Math.Abs(x - l.X) : double.PositiveInfinity;
    }
}

/// <summary>A section handle's vertical line: at <paramref name="X"/> from <paramref name="Top"/> to <paramref name="Bottom"/>.</summary>
public readonly record struct HandleLine(double X, double Top, double Bottom);
