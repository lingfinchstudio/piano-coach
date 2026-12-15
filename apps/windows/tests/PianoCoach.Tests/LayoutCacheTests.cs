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
        foreach (var damaged in new[] { bytes[..(bytes.Length / 2)], [.. bytes, 0], [.. bytes.Take(40), .. Enumerable.Repeat((byte)0xFF, 64)] })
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

    public static TheoryData<string> Parts => ["timemap", "mei", "svg"];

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
        cache.Write(key, part switch
        {
            "timemap" => kept with { Timemap = Spoil(kept.Timemap) },
            "mei" => kept with { Mei = Spoil(kept.Mei) },
            _ => kept with { PageSvgs = [Spoil(kept.PageSvgs[0]), .. kept.PageSvgs.Skip(1)] },
        });

        Assert.Equal(Snapshot(fresh), Snapshot(ScoreDocument.Load(tk, xml, cache: cache)));
        Assert.Equivalent(Usable(kept), Usable(cache.TryRead(key)!));
        AssertKeptLayoutIsRead(tk, () => Assert.Equal(Snapshot(fresh), Snapshot(ScoreDocument.Load(tk, xml, cache: cache))));
    }

    // A damaged timemap fails first while the pages still normalize: only their damage is a miss, never running out of
    // memory or being cancelled (injected, not provoked).
    [Theory]
    [InlineData("damage", false)]
    [InlineData("oom", true)]
    [InlineData("cancel", true)]
    [InlineData("nested oom", true)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2201", Justification = "Injected failure; no memory is exhausted.")]
    public void OnlyDamageWhileNormalizingKeptPagesIsAMiss(string kind, bool fatal)
    {
        Exception failure = kind switch
        {
            "damage" => new FormatException("bad kept text"),
            "oom" => new OutOfMemoryException(),
            "cancel" => new OperationCanceledException(),
            _ => new AggregateException(new AggregateException(new OutOfMemoryException())),
        };
        var layout = new VerovioLayout("!", "", new ThrowingPages(failure), new Dictionary<string, int>(), new Dictionary<string, int>());

        var thrown = Record.Exception(() => Assert.Null(ScoreDocument.FromLayout("", "<score-partwise/>", layout)));

        Assert.Equal(fatal, thrown is not null && IsFatal(thrown));
    }

    private static bool IsFatal(Exception e) => e is OutOfMemoryException or OperationCanceledException
        || (e is AggregateException all && all.InnerExceptions.Any(IsFatal));

    private sealed class ThrowingPages(Exception failure) : IReadOnlyList<string>
    {
        public int Count => 1;

        public string this[int index] => throw failure;

        public IEnumerator<string> GetEnumerator() => throw failure;

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ZoomPagesWhoseSvgDoesNotParseAreLaidOutAgainAndReplaced(bool pagesOnly)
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

        var key = Path.GetFileNameWithoutExtension(Directory.GetFiles(_dir, "*.layout").Single());
        var kept = cache.TryRead(key)!;
        cache.Write(key, kept with { PageSvgs = [.. kept.PageSvgs.SkipLast(1), Spoil(kept.PageSvgs[^1])] });

        Assert.Equal(JsonSerializer.Serialize(fresh), JsonSerializer.Serialize(ScoreDocument.Render(tk, xml, 1200, cache: cache)));
        AssertKeptLayoutIsRead(tk, () => Assert.Equal(JsonSerializer.Serialize(fresh), JsonSerializer.Serialize(ScoreDocument.Render(tk, xml, 1200, cache: cache))));
    }

    // Verovio's generated ids differ between layouts: what a damaged layout is compared by after it is replaced.
    private static object Usable(VerovioLayout layout) => new { layout.PageSvgs.Count, layout.UndrawnPages, layout.Pitches };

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
        var layout = new VerovioLayout("[]", "<mei/>", ["<svg/>"], new Dictionary<string, int> { ["n1"] = -1 }, new Dictionary<string, int> { ["n2"] = 61 });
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
