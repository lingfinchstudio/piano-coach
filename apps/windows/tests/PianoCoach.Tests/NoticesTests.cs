using System.Text.RegularExpressions;
using System.Xml.Linq;
using PianoCoach.App;

namespace PianoCoach.Tests;

/// <summary>The About / licenses screen states what the app really ships (W9).</summary>
public partial class NoticesTests
{
    private static readonly string[] PackageProjects = ["PianoCoach.App", "PianoCoach.Playback"];

    private static readonly string WindowsDir = Path.Combine(Path.GetDirectoryName(FixtureTests.FixturesDir)!, "apps", "windows");

    [Fact]
    public void PackageVersionsMatchTheAppProject()
    {
        var refs = PackageProjects
            .SelectMany(p => XDocument.Load(Path.Combine(WindowsDir, "src", p, p + ".csproj")).Descendants("PackageReference"))
            .ToDictionary(r => (string)r.Attribute("Include")!, r => (string)r.Attribute("Version")!);

        Assert.All(refs, r => Assert.Contains(ThirdPartyNotices.Components, c => c.Package == r.Key));
        Assert.All(ThirdPartyNotices.Components.Where(c => c.Package is not null), c => Assert.Equal(refs[c.Package!], c.Version));
    }

    [Fact]
    public void VerovioMatchesTheBuildScript()
    {
        var script = File.ReadAllText(Path.Combine(WindowsDir, "native", "build-verovio.ps1"));
        var tag = TagDefault().Match(script).Groups[1].Value;

        Assert.Equal(ThirdPartyNotices.VerovioTag, tag);
        var verovio = Assert.Single(ThirdPartyNotices.Components, c => c.Name == "Verovio");
        Assert.Equal("version-" + verovio.Version, tag);
        Assert.EndsWith("/tree/" + tag, verovio.SourceUrl, StringComparison.Ordinal);
        Assert.StartsWith("GNU LGPL-3.0", verovio.License, StringComparison.Ordinal);
    }

    [Fact]
    public void BuiltVerovioShipsItsLicenseFiles()
    {
        var dir = Environment.GetEnvironmentVariable("VEROVIO_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return; // not configured locally; CI always sets VEROVIO_DIR
        }

        Assert.All(ThirdPartyNotices.VerovioLicenseFiles, f => Assert.True(File.Exists(Path.Combine(dir, f)), f));
        Assert.Contains(ThirdPartyNotices.VerovioTag, File.ReadAllText(Path.Combine(dir, "verovio-source.txt")), StringComparison.Ordinal);
    }

    /// <summary>The full pieces the app bundles are the PDMX fixtures, shipped under their names, with SOURCES.md's licence.</summary>
    [Fact]
    public void BundledFullPiecesMatchTheirSourcesAndTheAppProject()
    {
        var sources = File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, "complex", "SOURCES.md"));
        var links = XDocument.Load(Path.Combine(WindowsDir, "src", "PianoCoach.App", "PianoCoach.App.csproj"))
            .Descendants("Content")
            .Where(c => ((string?)c.Attribute("Link"))?.StartsWith(@"Scores\", StringComparison.Ordinal) == true)
            .Where(c => !((string)c.Attribute("Include")!).Contains('*', StringComparison.Ordinal))
            .ToDictionary(c => (string)c.Attribute("Link")!, c => (string)c.Attribute("Include")!);

        Assert.Equal(3, ThirdPartyNotices.BundledScores.Length);
        Assert.All(ThirdPartyNotices.BundledScores, s =>
        {
            Assert.Equal(@"..\..\..\..\fixtures\complex\scores\" + s.Fixture, links[@"Scores\" + s.File]);
            Assert.True(File.Exists(Path.Combine(FixtureTests.FixturesDir, "complex", "scores", s.Fixture)), s.Fixture);
            Assert.False(File.Exists(Path.Combine(FixtureTests.FixturesDir, "scores", s.File)), $"{s.File} would replace a bundled example");
            Assert.False(File.Exists(Path.Combine(FixtureTests.FixturesDir, "library", "scores", s.File)), $"{s.File} would replace a library piece");
            var row = Assert.Single(sources.Split('\n'), l => l.StartsWith($"| `{s.Fixture}` |", StringComparison.Ordinal));
            Assert.Contains($"| {s.Work} |", row, StringComparison.Ordinal);
            Assert.Contains($"| {s.License} <{s.LicenseUrl}> |", row, StringComparison.Ordinal);
            Assert.Equal($"{s.Work} · from PDMX / MuseScore.com · {s.License}", s.Attribution);
            Assert.Contains(ThirdPartyNotices.Components, c => c.Name == s.Title && c.License == s.License);
        });
        Assert.DoesNotContain(links.Values, v => v.Contains("synthetic", StringComparison.Ordinal) || v.Contains("rejected", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"\[string\]\$Tag\s*=\s*""([^""]+)""")]
    private static partial Regex TagDefault();

    private static readonly string NoticesPath = Path.Combine(WindowsDir, "native", ThirdPartyNotices.VerovioNoticesFile);

    private static readonly string Rule = new('=', 72);

    [Fact]
    public void VerovioNoticesCoverEveryBundledComponent()
    {
        var text = File.ReadAllText(NoticesPath);
        var sections = text.Split(Rule).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        Assert.Contains("Verovio " + ThirdPartyNotices.VerovioTag["version-".Length..], sections[0], StringComparison.Ordinal);
        Assert.Equal(ThirdPartyNotices.VerovioBundled.Length, sections.Count - 1);
        Assert.All(ThirdPartyNotices.VerovioBundled, b => Assert.Single(sections, s => s.Contains(b.Notice, StringComparison.Ordinal)));
        Assert.DoesNotContain(sections, s => s.StartsWith("humlib", StringComparison.Ordinal)); // NO_HUMDRUM_SUPPORT
    }

    [Fact]
    public void TheAppShipsTheCommittedVerovioNotices()
    {
        var shipped = XDocument.Load(Path.Combine(WindowsDir, "src", "PianoCoach.App", "PianoCoach.App.csproj"))
            .Descendants("Content")
            .Where(c => (string?)c.Attribute("Link") == @"verovio\" + ThirdPartyNotices.VerovioNoticesFile);

        var item = Assert.Single(shipped);
        Assert.Equal(@"..\..\native\" + ThirdPartyNotices.VerovioNoticesFile, (string?)item.Attribute("Include"));
        Assert.Equal("PreserveNewest", (string?)item.Attribute("CopyToOutputDirectory"));
    }

    /// <summary>Where build-verovio.ps1 has the upstream source checked out, its license texts appear verbatim.</summary>
    [Fact]
    public void VerovioNoticesQuoteTheUpstreamLicenseTexts()
    {
        var src = Path.Combine(WindowsDir, "native", "build", "verovio-src");
        if (!Directory.Exists(src))
        {
            return; // CI restored native\out from its cache and did not clone the source
        }

        var notices = Words(File.ReadAllText(NoticesPath));
        foreach (var file in new[] { "include/json/LICENSE", "include/tuning-library/LICENSE.md" })
        {
            Assert.Contains(Words(File.ReadAllText(Path.Combine(src, file))), notices, StringComparison.Ordinal);
        }

        foreach (var (file, from, to) in new[]
        {
            ("include/pugi/pugixml.hpp", "Copyright (c) 2006", "OTHER DEALINGS IN THE SOFTWARE."),
            ("include/zip/zip_file.hpp", "Copyright (c) 2014", "OTHER DEALINGS IN\n// THE SOFTWARE"),
            ("src/crc/crc.cpp", "Copyright (c) 2000", "publication or distribution."),
            ("include/win32/win_dirent.h", "Copyright (C) 2006", "https://github.com/tronkko/dirent"),
        })
        {
            var code = File.ReadAllText(Path.Combine(src, file)).ReplaceLineEndings("\n");
            var start = code.IndexOf(from, StringComparison.Ordinal);
            var end = code.IndexOf(to, start, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, file);
            Assert.Contains(Words(code[start..(end + to.Length)]), notices, StringComparison.Ordinal);
        }
    }

    /// <summary>Text without comment markers, with whitespace collapsed to single spaces.</summary>
    private static string Words(string text) =>
        string.Join(' ', text.ReplaceLineEndings("\n").Split('\n')
            .Select(l => CommentMarker().Replace(l, ""))
            .SelectMany(l => l.Split(' ', '\t'))
            .Where(w => w.Length > 0));

    [GeneratedRegex(@"^\s*(\*|//|/\*)\s?")]
    private static partial Regex CommentMarker();
}
