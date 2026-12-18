using System.Text.Json;
using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>A score opened from its kept layout is the score Verovio lays out, without asking Verovio again.</summary>
public sealed class LayoutCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pc-layouts-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    public static TheoryData<string> Corpus => ["twinkle", "debussy-clair-de-lune", "chopin-nocturne-op9-no2", "beethoven-moonlight-3"];

    [Theory]
    [MemberData(nameof(Corpus))]
    public void AKeptLayoutOpensTheSameScoreWithoutVerovio(string id)
    {
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        var xml = LibraryCatalogTests.Xml(id);
        var cache = new LayoutCache(_dir);
        var fresh = ScoreDocument.Load(tk, xml, 1800, cache: cache);
        Assert.Single(Directory.GetFiles(_dir, "*.layout"));

        // Verovio now holds another score: a kept layout must not need it.
        var other = ScoreDocument.Load(tk, File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, "scores", "c-major-scale.musicxml")), 1800);
        var kept = ScoreDocument.Load(tk, xml, 1800, cache: cache);
        Assert.Equal(other.Pages.Count, tk.PageCount);

        Assert.Equal(Snapshot(fresh), Snapshot(kept));
        var zoomed = ScoreDocument.Render(tk, xml, 1200, measureIds: fresh.Timeline.MeasureIds, cache: cache);
        Assert.Equal(2, Directory.GetFiles(_dir, "*.layout").Length);
        ScoreDocument.Load(tk, File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, "scores", "c-major-scale.musicxml")), 1800);
        var zoomedAgain = ScoreDocument.Render(tk, xml, 1200, measureIds: fresh.Timeline.MeasureIds, cache: cache);
        Assert.Equal(other.Pages.Count, tk.PageCount);
        Assert.Equal(JsonSerializer.Serialize(zoomed), JsonSerializer.Serialize(zoomedAgain));
    }

    [Fact]
    public void ADamagedLayoutIsLaidOutAgainAndReplaced()
    {
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        var xml = File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, "scores", "c-major-scale.musicxml"));
        var cache = new LayoutCache(_dir);
        var fresh = ScoreDocument.Load(tk, xml, cache: cache);
        var file = Directory.GetFiles(_dir, "*.layout").Single();
        var bytes = File.ReadAllBytes(file);
        foreach (var damaged in new[] { bytes[..(bytes.Length / 2)], [.. bytes, 0], [.. bytes.Take(40), .. Enumerable.Repeat((byte)0xFF, 64)], Flipped(bytes) })
        {
            File.WriteAllBytes(file, damaged);
            Assert.Equal(Snapshot(fresh), Snapshot(ScoreDocument.Load(tk, xml, cache: cache)));
            Assert.Equal(bytes.Length, new FileInfo(file).Length);

            // Laid out again with the toolkit holding another score: the replacement is read, not Verovio.
            ScoreDocument.Load(tk, LibraryCatalogTests.Xml("chopin-nocturne-op9-no2"));
            var pages = tk.PageCount;
            Assert.Equal(Snapshot(fresh), Snapshot(ScoreDocument.Load(tk, xml, cache: cache)));
            Assert.Equal(pages, tk.PageCount);
        }
    }

    // A file that reads well but holds damaged text: one bad leading character in what is then parsed.
    private static string Spoil(string text) => "!" + text[1..];

    [Fact]
    public void VerovioGivesTheFirstPageEarlyAndTheSameAsTheScoresFirstPage()
    {
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        var xml = LibraryCatalogTests.Xml("beethoven-moonlight-3");
        var cache = new LayoutCache(_dir);
        var early = new List<SvgForDirect2D.Page>();
        var doc = ScoreDocument.Load(tk, xml, 1800, cache: cache, firstPage: early.Add);
        var page = Assert.Single(early);
        Assert.Same(doc.Pages[0], page);
        Assert.True(doc.Pages.Count > 1);
        // Drawn before the timemap, yet the page Verovio draws once the whole score is laid out (no fingering here).
        Assert.Equal(JsonSerializer.Serialize(SvgForDirect2D.Normalize(tk.RenderToSvg(1))), JsonSerializer.Serialize(page));

        // A kept layout opens whole at once: there is no early page.
        ScoreDocument.Load(tk, xml, 1800, cache: cache, firstPage: early.Add);
        Assert.Single(early);
    }

    public static TheoryData<string> Parts => ["timemap", "mei"];

    // One bit changed in the middle (in a page's SVG for a layout of a long score): the hash no longer matches.
    private static byte[] Flipped(byte[] bytes)
    {
        var copy = bytes.ToArray();
        copy[copy.Length / 2] ^= 0x01;
        return copy;
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void ALayoutWhoseTextDoesNotParseIsLaidOutAgainAndReplaced(string part)
    {
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        var xml = LibraryCatalogTests.Xml("chopin-nocturne-op9-no2");
        var cache = new LayoutCache(_dir);
        var fresh = ScoreDocument.Load(tk, xml, cache: cache);
        var key = Path.GetFileNameWithoutExtension(Directory.GetFiles(_dir, "*.layout").Single());
        var kept = cache.TryRead(key)!;
        cache.Write(key, part == "timemap" ? kept with { Timemap = Spoil(kept.Timemap) } : kept with { Mei = Spoil(kept.Mei) });

        Assert.Equal(Snapshot(fresh), Snapshot(ScoreDocument.Load(tk, xml, cache: cache)));
        Assert.Equivalent(Usable(kept), Usable(cache.TryRead(key)!));
        AssertKeptLayoutIsRead(tk, () => Assert.Equal(Snapshot(fresh), Snapshot(ScoreDocument.Load(tk, xml, cache: cache))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DamagedZoomPagesAreLaidOutAgainAndReplaced(bool pagesOnly)
    {
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        var xml = LibraryCatalogTests.Xml("chopin-nocturne-op9-no2");
        var cache = new LayoutCache(_dir);

        // Pages only (a zoom) or a full load at that width: either is what a zoom to that width reads.
        var fresh = ScoreDocument.Render(tk, xml, 1200);
        if (pagesOnly)
        {
            ScoreDocument.Render(tk, xml, 1200, cache: cache);
        }
        else
        {
            ScoreDocument.Load(tk, xml, 1200, cache: cache);
        }

        var file = Directory.GetFiles(_dir, "*.layout").Single();
        File.WriteAllBytes(file, Flipped(File.ReadAllBytes(file)));

        Assert.Equal(JsonSerializer.Serialize(fresh), JsonSerializer.Serialize(ScoreDocument.Render(tk, xml, 1200, cache: cache)));
        AssertKeptLayoutIsRead(tk, () => Assert.Equal(JsonSerializer.Serialize(fresh), JsonSerializer.Serialize(ScoreDocument.Render(tk, xml, 1200, cache: cache))));
    }

    // Verovio's generated ids differ between layouts: what a damaged layout is compared by after it is replaced.
    private static object Usable(VerovioLayout layout) => new { layout.Pages.Count, layout.UndrawnPages, layout.Pitches };

    // `read` with the toolkit holding another score: it reads a kept layout, not Verovio's.
    private static void AssertKeptLayoutIsRead(VerovioToolkit tk, Action read)
    {
        ScoreDocument.Load(tk, File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, "scores", "c-major-scale.musicxml")));
        var pages = tk.PageCount;
        read();
        Assert.Equal(pages, tk.PageCount);
    }

    [Fact]
    public void TheKeyIsTheScoreTheOptionsAndTheVerovioVersion()
    {
        var key = LayoutCache.KeyFor("<score/>", "{\"pageWidth\":2100}", "6.4.1");
        Assert.Equal(key, LayoutCache.KeyFor("<score/>", "{\"pageWidth\":2100}", "6.4.1"));
        Assert.NotEqual(key, LayoutCache.KeyFor("<score />", "{\"pageWidth\":2100}", "6.4.1"));
        Assert.NotEqual(key, LayoutCache.KeyFor("<score/>", "{\"pageWidth\":2000}", "6.4.1"));
        Assert.NotEqual(key, LayoutCache.KeyFor("<score/>", "{\"pageWidth\":2100}", "6.5.0"));
    }

    [Fact]
    public void OnlyTheMostRecentlyUsedLayoutsAreKept()
    {
        var cache = new LayoutCache(_dir) { Keep = 2 };
        var layout = new VerovioLayout("[]", "<mei/>",
            [new SvgForDirect2D.Page("<svg/>", 1, 2, [new("m1", 0, 0.1, 0.2, 0.3, 0.4)], new Dictionary<string, int> { ["n1"] = 0 }, [new(0, 0.1, 0.4, 0.15, 0.35)], [new("n1", 0.2, 0.3)]),
             new SvgForDirect2D.Page("<svg/>", 3, 4)],
            new Dictionary<string, int> { ["n1"] = -1 }, new Dictionary<string, int> { ["n2"] = 61 });
        cache.Write("a", layout);
        File.SetLastWriteTimeUtc(Path.Combine(_dir, "a.layout"), DateTime.UtcNow.AddMinutes(-2));
        cache.Write("b", layout);
        File.SetLastWriteTimeUtc(Path.Combine(_dir, "b.layout"), DateTime.UtcNow.AddMinutes(-1));
        Assert.NotNull(cache.TryRead("a"));
        cache.Write("c", layout);

        Assert.Equal(["a.layout", "c.layout"], Directory.GetFiles(_dir).Select(Path.GetFileName).Order());
        Assert.Equivalent(layout, cache.TryRead("a"));
        Assert.Null(cache.TryRead("b"));
    }

    [Theory]
    [MemberData(nameof(Corpus))]
    public void ATimelineWorkedOutAlongsideTheLayoutIsTheSameScore(string id)
    {
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        using var other = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        var xml = LibraryCatalogTests.Xml(id);
        var serial = new LayoutCache(Path.Combine(_dir, "serial"));
        var parallel = new LayoutCache(Path.Combine(_dir, "parallel"));
        var asked = 0;

        var alone = ScoreDocument.Load(tk, xml, 1800, cache: serial);
        var alongside = ScoreDocument.Load(tk, xml, 1800, cache: parallel, timing: () => { asked++; return other; });

        Assert.Equal(1, asked);
        Assert.Equal(Snapshot(alone), Snapshot(alongside));
        // The kept layout (timemap, MEI, pitches, pages) is the same, but for when Verovio wrote its MEI.
        var key = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.Combine(_dir, "serial")).Single());
        Assert.Equal(Kept(serial.TryRead(key)!), Kept(parallel.TryRead(key)!));
        // A kept layout needs no other toolkit.
        ScoreDocument.Load(tk, xml, 1800, cache: parallel, timing: () => { asked++; return other; });
        Assert.Equal(1, asked);
    }

    [Fact]
    public void AScoreVerovioCannotLoadLeavesBothToolkitsFree()
    {
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        using var other = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        Assert.ThrowsAny<Exception>(() => ScoreDocument.Load(tk, "<not-a-score/>", timing: () => other));

        var xml = File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, "scores", "c-major-scale.musicxml"));
        Assert.Equal(Snapshot(ScoreDocument.Load(tk, xml)), Snapshot(ScoreDocument.Load(tk, xml, timing: () => other)));
    }

    private static string Kept(VerovioLayout layout) =>
        JsonSerializer.Serialize(layout with { Mei = System.Text.RegularExpressions.Regex.Replace(layout.Mei, "isodate=\"[^\"]*\"", "isodate=\"\"") });

    private static string Snapshot(ScoreDocument doc) => JsonSerializer.Serialize(new
    {
        doc.Pages,
        PageOf = doc.Timeline.PlaybackNotes().SelectMany(n => n.NoteIds).Distinct().ToDictionary(id => id, doc.PageOf),
        doc.Timeline.MeasureIds,
        Expected = Enum.GetValues<Hands>().Select(h => doc.Timeline.ExpectedEvents(h)).ToList(),
        Playback = doc.Timeline.PlaybackNotes(),
        Performance = doc.Timeline.PerformancePlaybackNotes(),
        Marks = doc.Timeline.PerformanceMeasureMarks(),
        doc.Timeline.TempoMap,
    });
}
