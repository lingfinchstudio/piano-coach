using System.Diagnostics;
using System.Text;
using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>ST-5: every file under fixtures/bad fails with its cause, quickly, before any layout; normal scores still pass.</summary>
public class BadScoreTests
{
    private static readonly string BadDir = Path.Combine(FixtureTests.FixturesDir, "bad");

    /// <summary>The generated 100 001-measure score of fixtures/bad/README.md.</summary>
    internal static string HugeScore(int measures = 100_001)
    {
        const string Note = "<note><pitch><step>C</step><octave>4</octave></pitch><duration>4</duration><type>whole</type></note>";
        var xml = new StringBuilder("""
            <?xml version="1.0" encoding="UTF-8"?>
            <score-partwise version="4.0"><part-list><score-part id="P1"><part-name>Piano</part-name></score-part></part-list><part id="P1">

            """);
        xml.Append("<measure number=\"1\"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>")
            .Append(Note).Append("</measure>\n");
        for (var n = 2; n <= measures; n++)
        {
            xml.Append("<measure number=\"").Append(n).Append("\">").Append(Note).Append("</measure>\n");
        }

        return xml.Append("</part></score-partwise>\n").ToString();
    }

    private static ScoreImportException Fails(byte[] data)
    {
        var clock = Stopwatch.StartNew();
        var failure = Assert.Throws<ScoreImportException>(() => ScoreImport.MusicXml(data));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
        return failure;
    }

    [Theory]
    [InlineData("empty.musicxml", ImportFailure.Empty)]
    [InlineData("truncated.mxl", ImportFailure.NotMusicXml)]
    [InlineData("unparseable.musicxml", ImportFailure.NotMusicXml)]
    public void EachBadFixtureFailsWithItsCause(string file, ImportFailure reason) =>
        Assert.Equal(reason, Fails(File.ReadAllBytes(Path.Combine(BadDir, file))).Reason);

    [Fact]
    public void EveryBadFixtureIsCovered() =>
        Assert.Equal(["empty.musicxml", "truncated.mxl", "unparseable.musicxml"],
            Directory.GetFiles(BadDir).Select(Path.GetFileName).Where(n => n != "README.md").Order(StringComparer.Ordinal));

    [Fact]
    public void AnUnparseableScoreNamesTheParsersCause()
    {
        var message = Fails(File.ReadAllBytes(Path.Combine(BadDir, "unparseable.musicxml"))).Message;
        Assert.StartsWith("The file is not valid MusicXML: ", message, StringComparison.Ordinal);
        Assert.Contains("Line ", message, StringComparison.Ordinal);
    }

    [Fact]
    public void AScoreOfTooManyMeasuresIsRefusedBeforeLayout()
    {
        var failure = Fails(Encoding.UTF8.GetBytes(HugeScore()));
        Assert.Equal(ImportFailure.TooLong, failure.Reason);
        Assert.Equal("The score has 100,001 measures; Piano Coach opens scores of up to 5,000.", failure.Message);
    }

    [Fact]
    public void TheMeasureLimitCountsTheFirstPartOnly()
    {
        ScoreImport.Check(HugeScore(ScoreImport.MaxMeasures));
        Assert.Throws<ScoreImportException>(() => ScoreImport.Check(HugeScore(ScoreImport.MaxMeasures + 1)));
        // Two parts of 3 000 measures each are a 3 000-measure score.
        var part = string.Concat(Enumerable.Range(1, 3000).Select(n => $"<measure number=\"{n}\"/>"));
        ScoreImport.Check($"<score-partwise><part-list/><part id=\"P1\">{part}</part><part id=\"P2\">{part}</part></score-partwise>");
        var timewise = string.Concat(Enumerable.Range(1, ScoreImport.MaxMeasures + 1).Select(n => $"<measure number=\"{n}\"><part id=\"P1\"/></measure>"));
        Assert.Equal(ImportFailure.TooLong, Assert.Throws<ScoreImportException>(() => ScoreImport.Check($"<score-timewise>{timewise}</score-timewise>")).Reason);
    }

    private static readonly string[] BundledDirs = ["scores", "library/scores", "complex/scores"];

    public static TheoryData<string> BundledScores() =>
        [.. BundledDirs
            .SelectMany(d => Directory.GetFiles(Path.Combine(FixtureTests.FixturesDir, d), "*.musicxml"))
            .Select(p => Path.GetRelativePath(FixtureTests.FixturesDir, p))];

    [Theory]
    [MemberData(nameof(BundledScores))]
    public void EveryBundledScorePassesTheCheck(string file) =>
        Assert.NotEmpty(ScoreImport.MusicXml(File.ReadAllBytes(Path.Combine(FixtureTests.FixturesDir, file))));
}
