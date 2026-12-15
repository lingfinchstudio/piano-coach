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
