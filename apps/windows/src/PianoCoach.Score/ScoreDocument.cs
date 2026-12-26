using System.Text.Json.Nodes;

namespace PianoCoach.Score;

/// <summary>A loaded score: its R1 timeline, its drawn pages, and the link from a note id to its page.</summary>
public sealed class ScoreDocument
{
    private readonly Dictionary<string, int> _pageOfNote;

    private ScoreDocument(string musicXml, ScoreTimeline timeline, IReadOnlyList<SvgForDirect2D.Page> pages, Dictionary<string, int> pageOfNote)
    {
        MusicXml = musicXml;
        Timeline = timeline;
        Pages = pages;
        _pageOfNote = pageOfNote;
    }

    /// <summary>The MusicXML it was loaded from, kept to lay it out again at another width or zoom.</summary>
    public string MusicXml { get; }

    public ScoreTimeline Timeline { get; }

    /// <summary>Pages normalized for Direct2D, in order.</summary>
    public IReadOnlyList<SvgForDirect2D.Page> Pages { get; }

    /// <summary>0-based page that draws <paramref name="noteId"/>, or -1.</summary>
    public int PageOf(string noteId) => _pageOfNote.GetValueOrDefault(noteId, -1);

    /// <summary>Verovio's scale: a page <c>pageWidth</c> units wide is drawn <c>pageWidth * Scale / 100</c> SVG pixels wide.</summary>
    public const int Scale = 40;

    /// <summary>The Verovio page width (in its units) whose page is <paramref name="pixels"/> SVG pixels wide.</summary>
    public static int PageWidthFor(double pixels) => (int)Math.Clamp(Math.Round(pixels * 100 / Scale), 500, 60000);

    /// <param name="pageWidth">Verovio page width in its units (default page is 2100).</param>
    /// <param name="firstPage">
    /// When Verovio lays the score out (it was not kept), given its first page as soon as that is drawn, before the
    /// timeline and the other pages; it is the same page as <see cref="Pages"/>[0]. Called on the loading thread.
    /// </param>
    /// <param name="cache">
    /// Where Verovio's output for this score and layout is kept: when it is there and usable, Verovio does not load, lay
    /// out or render the score (only its version is asked, for the key), unless the score needs a pitch only Verovio
    /// knows; otherwise (missing, unreadable or damaged: then it is removed) it is laid out afresh and put there.
    /// </param>
    /// <param name="timing">
    /// Gives another toolkit (asked only when the score is laid out) that works out its timeline (timemap, MEI, pitches) on another thread
    /// while <paramref name="toolkit"/> lays out and draws the pages. It loads the score without page breaks, which spares
    /// the layout: Verovio's timemap and ids do not depend on it. Both are done when this returns, even when it throws.
    /// </param>
    public static ScoreDocument Load(VerovioToolkit toolkit, string musicXml, int pageWidth = 2100, int scale = Scale, LayoutCache? cache = null, Action<SvgForDirect2D.Page>? firstPage = null, Func<VerovioToolkit>? timing = null)
    {
        var key = cache is null ? null : LayoutCache.KeyFor(musicXml, LayoutOptions(pageWidth, scale).ToJsonString(), toolkit.Version);
        if (key is not null && cache!.TryRead(key) is { } layout)
        {
            if (FromLayout(musicXml, layout) is { } cached)
            {
                return cached;
            }

            cache.Remove(key);
        }

        var staffed = VerovioToolkit.StaffCountsUpFront(musicXml);
        var other = timing?.Invoke();
        var timed = other is null ? null : Task.Run(() => TimelineOf(other, staffed, musicXml, pageWidth, scale));
        Timed own;
        List<SvgForDirect2D.Page> pages;
        try
        {
            SetLayout(toolkit, pageWidth, scale);
            toolkit.LoadData(staffed);
            var fingers = FingersOf(toolkit.ResourcePath, musicXml);
            var first = toolkit.PageCount > 0 ? SvgForDirect2D.Normalize(toolkit.RenderToSvg(1), fingers) : null;
            if (first is not null)
            {
                firstPage?.Invoke(first);
            }

            own = timed is null ? TimelineOf(toolkit, null, musicXml, pageWidth, scale) : default;
            var svgs = Enumerable.Range(2, Math.Max(0, toolkit.PageCount - 1)).Select(toolkit.RenderToSvg).ToList();
            pages = first is null ? [] : [first, .. Normalize(fingers, svgs)];
        }
        catch when (timed is not null)
        {
            // The other toolkit is free only once it is done; its own failure is this one's.
            ((IAsyncResult)timed).AsyncWaitHandle.WaitOne();
            throw;
        }

        var (timemap, mei, pitches, timeline) = timed is null ? own : timed.GetAwaiter().GetResult();
        var undrawn = new Dictionary<string, int>(StringComparer.Ordinal);
        var map = PageMap(timeline, pages, id => undrawn[id] = toolkit.GetPageWithElement(id) - 1);
        if (key is not null)
        {
            cache!.Write(key, new VerovioLayout(timemap, mei, pages, undrawn, pitches));
        }

        return new ScoreDocument(musicXml, timeline, pages, map);
    }

    private readonly record struct Timed(string Timemap, string Mei, Dictionary<string, int> Pitches, ScoreTimeline Timeline);

    // Verovio's timeline of the score: on a toolkit of its own, loaded (staffed) without breaks; or on the one that has just laid it out.
    private static Timed TimelineOf(VerovioToolkit toolkit, string? staffed, string musicXml, int pageWidth, int scale)
    {
        if (staffed is not null)
        {
            var options = LayoutOptions(pageWidth, scale);
            options["breaks"] = "none";
            toolkit.SetOptions(options);
            toolkit.LoadData(staffed);
        }

        var timemap = toolkit.RenderToTimemap();
        var mei = toolkit.GetMei();
        var pitches = new Dictionary<string, int>(StringComparer.Ordinal);
        var timeline = ScoreTimeline.Parse(timemap, mei, id => pitches[id] = toolkit.GetMidiPitch(id), musicXml);
        return new Timed(timemap, mei, pitches, timeline);
    }

    // The score from a kept layout, with no Verovio load, layout or render; null when it would need one (the layout lacks an answer) or
    // its content does not parse (a file whose hash matches can still hold text this build cannot read).
    private static ScoreDocument? FromLayout(string musicXml, VerovioLayout layout)
    {
        try
        {
            var timeline = ScoreTimeline.Parse(layout.Timemap, layout.Mei,
                id => layout.Pitches.TryGetValue(id, out var pitch) ? pitch : throw new NeedsVerovioException(), musicXml);
            var pages = layout.Pages.ToList();
            return new ScoreDocument(musicXml, timeline, pages,
                PageMap(timeline, pages, id => layout.UndrawnPages.TryGetValue(id, out var page) ? page : throw new NeedsVerovioException()));
        }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
        {
            // The cache is disposable: whatever parsing a kept layout's text throws makes it a miss. Only kept text is
            // parsed under this catch, never a fresh layout, so no failure of Verovio is hidden.
            return null;
        }
    }

    // The pages of a kept layout at this width (its own or a full load's); null when none is kept.
    private static List<SvgForDirect2D.Page>? KeptPages(LayoutCache cache, params string[] keys) =>
        keys.Select(cache.TryRead).FirstOrDefault(l => l is not null)?.Pages.ToList();

    // The drawn pages already name their notes. Verovio's repeat copies (id-rendN) are on no page, as it says itself.
    // Only any other id goes to undrawnPage (one Verovio call per note was most of the load time of a long score).
    private static Dictionary<string, int> PageMap(ScoreTimeline timeline, List<SvgForDirect2D.Page> pages, Func<string, int> undrawnPage)
    {
        var drawn = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = pages.Count - 1; i >= 0; i--)
        {
            foreach (var id in pages[i].MeasureOfNote?.Keys ?? [])
            {
                drawn[id] = i;
            }
        }

        var map = new Dictionary<string, int>();
        foreach (var id in timeline.PlaybackNotes().SelectMany(n => n.NoteIds).Distinct())
        {
            map[id] = drawn.TryGetValue(id, out var page) ? page
                : ScoreTimeline.WrittenNoteOf(id) is not null ? -1
                : undrawnPage(id);
        }

        return map;
    }

    private sealed class NeedsVerovioException : Exception;

    /// <summary>
    /// Lays <paramref name="musicXml"/> out again <paramref name="pageWidth"/> units wide: the systems reflow, note ids
    /// stay those of <see cref="Load"/> (they are the MusicXML's), so the timeline's note ids still find their notes.
    /// Verovio's generated ids (measures) are seeded per thread, so another load may name the measures afresh: given the
    /// timeline's <paramref name="measureIds"/>, the drawn measures (one box per measure, in document order) take them back.
    /// </summary>
    /// <param name="cache">Where the pages of this layout are kept: read from there when they are, else put there.</param>
    public static IReadOnlyList<SvgForDirect2D.Page> Render(VerovioToolkit toolkit, string musicXml, int pageWidth, int scale = Scale, IReadOnlyList<string>? measureIds = null, LayoutCache? cache = null)
    {
        // Pages only: its own key, so a full load never reads it. A full load's layout at this width has the same pages.
        var options = LayoutOptions(pageWidth, scale).ToJsonString();
        var key = cache is null ? null : LayoutCache.KeyFor(musicXml, options + "\npages", toolkit.Version);
        List<SvgForDirect2D.Page> pages;
        if (key is not null && KeptPages(cache!, key, LayoutCache.KeyFor(musicXml, options, toolkit.Version)) is { } kept)
        {
            pages = kept;
        }
        else
        {
            SetLayout(toolkit, pageWidth, scale);
            toolkit.LoadData(VerovioToolkit.StaffCountsUpFront(musicXml));
            var svgs = Enumerable.Range(1, toolkit.PageCount).Select(toolkit.RenderToSvg).ToList();
            pages = Normalize(toolkit.ResourcePath, musicXml, svgs);
            if (key is not null)
            {
                cache!.Write(key, new VerovioLayout("", "", pages, new Dictionary<string, int>(), new Dictionary<string, int>()));
            }
        }

        return measureIds is null ? pages : WithMeasureIds(pages, measureIds);
    }

    /// <summary>The pages with their measure boxes named <paramref name="measureIds"/> in order; as they are if the counts differ.</summary>
    public static IReadOnlyList<SvgForDirect2D.Page> WithMeasureIds(IReadOnlyList<SvgForDirect2D.Page> pages, IReadOnlyList<string> measureIds)
    {
        if (pages.Sum(p => p.Measures?.Count ?? 0) != measureIds.Count)
        {
            return pages;
        }

        var next = 0;
        return [.. pages.Select(p => p.Measures is not { } boxes ? p : p with { Measures = [.. boxes.Select(b => b with { Id = measureIds[next++] })] })];
    }


    // Pages are normalized side by side (no Verovio call), kept in order.
    private static List<SvgForDirect2D.Page> Normalize(string resourcePath, string musicXml, IReadOnlyList<string> svgs) =>
        Normalize(FingersOf(resourcePath, musicXml), svgs);

    private static List<SvgForDirect2D.Page> Normalize(FingerGlyphs? fingers, IReadOnlyList<string> svgs) =>
        [.. svgs.AsParallel().AsOrdered().Select(svg => SvgForDirect2D.Normalize(svg, fingers))];

    private static FingerGlyphs? FingersOf(string resourcePath, string musicXml) =>
        musicXml.Contains("<fingering", StringComparison.Ordinal)
            ? FingerGlyphs.Load(resourcePath)?.WithColors(FingerColors(musicXml))
            : null;

    // The colour of each note's fingering that has one (see Fingering.Decorate), by note id.
    private static Dictionary<string, string> FingerColors(string musicXml)
    {
        var colors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in Fingering.Parse(musicXml).Descendants("fingering"))
        {
            if ((string?)f.Attribute("color") is { } color && f.Ancestors("note").FirstOrDefault()?.Attribute("id")?.Value is { } id)
            {
                colors[id] = color;
            }
        }

        return colors;
    }

    private static void SetLayout(VerovioToolkit toolkit, int pageWidth, int scale) => toolkit.SetOptions(LayoutOptions(pageWidth, scale));

    private static JsonObject LayoutOptions(int pageWidth, int scale) =>
        new()
        {
            ["xmlIdSeed"] = 1,
            ["pageWidth"] = pageWidth,
            ["scale"] = scale,
            ["adjustPageHeight"] = true,
            ["minLastJustification"] = 0,
            ["footer"] = "none",
            ["header"] = "none",
            ["svgAdditionalAttribute"] = new JsonArray("fing@startid"),
        };
}
