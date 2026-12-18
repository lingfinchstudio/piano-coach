using System.Text.Json.Nodes;
using System.Xml.Linq;
using PianoCoach.Score;

namespace PianoCoach.Tests;

public sealed class FingeringTests
{
    private static readonly string Dir = Path.Combine(FixtureTests.FixturesDir, "fingering");

    public static TheoryData<string> Cases() =>
        [.. Directory.GetFiles(Dir, "*.json").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void SuggestionsMatchTheSharedFixtures(string file)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(Dir, file)))!;
        var xml = File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, (string)fixture["score"]!));
        var expected = fixture["notes"]!.AsArray()
            .Select(n => $"{(int)n!["index"]!} {(string)n["pitch"]!} {(string)n["hand"]!} {(int)n["finger"]!}");
        var actual = Fingering.Suggest(xml)
            .Select(s => $"{s.Index} {s.Pitch} {(s.Hand == FingerHand.Right ? "R" : "L")} {s.Finger}");
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TheOuterNoteOfEachEventMatchesTheSharedFixture()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(Dir, "outer", "shared-letter.json")))!;
        var xml = File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, (string)fixture["score"]!));
        var outer = Fingering.Suggest(xml).Where(s => s.Outer).ToDictionary(s => s.Index);
        foreach (var ev in fixture["events"]!.AsArray())
        {
            var marked = ev!["notes"]!.AsArray().Select(n => (int)n!).Where(outer.ContainsKey).ToList();
            Assert.Equal([(int)ev["outer"]!], marked);
            Assert.Equal((string)ev["pitch"]!, outer[marked[0]].Pitch);
            Assert.Equal((string)ev["hand"]! == "R" ? FingerHand.Right : FingerHand.Left, outer[marked[0]].Hand);
        }
    }
    private const string Piece = """
        <score-partwise version="4.0"><part-list><score-part id="P1"><part-name>P</part-name></score-part></part-list>
        <part id="P1"><measure number="1"><attributes><divisions>1</divisions><time><beats>3</beats><beat-type>4</beat-type></time><staves>2</staves></attributes>
        <note><pitch><step>C</step><octave>4</octave></pitch><duration>1</duration><staff>1</staff></note>
        <note><pitch><step>E</step><octave>4</octave></pitch><duration>1</duration><staff>1</staff><notations><technical><fingering>2</fingering></technical></notations></note>
        <note><pitch><step>G</step><octave>4</octave></pitch><duration>1</duration><staff>1</staff><lyric><text>la</text></lyric></note>
        <backup><duration>3</duration></backup>
        <note><pitch><step>C</step><octave>3</octave></pitch><duration>3</duration><staff>2</staff></note>
        </measure></part></score-partwise>
        """;

    private static List<XElement> Notes(string xml) => [.. XDocument.Parse(xml).Descendants("note")];

    private static (string? Finger, string? Placement, string? Color) FingerOf(XElement note) =>
        note.Descendants("fingering").SingleOrDefault() is { } f ? (f.Value, (string?)f.Attribute("placement"), (string?)f.Attribute("color")) : (null, null, null);

    [Fact]
    public void TheUserMarkThenTheScoreThenASuggestionIsShown()
    {
        var notes = Notes(Fingering.Decorate(Piece, null, FingeringDisplay.All));
        Assert.Equal(("1", "above", Fingering.SuggestionColor), FingerOf(notes[0]));
        Assert.Equal(("2", "above", null), FingerOf(notes[1])); // the score's own fingering
        Assert.Equal(("5", "above", Fingering.SuggestionColor), FingerOf(notes[2]));
        Assert.Equal(("1", "below", Fingering.SuggestionColor), FingerOf(notes[3])); // left hand below
        Assert.Equal("notations", notes[2].Elements().ElementAt(notes[2].Elements().ToList().FindIndex(e => e.Name == "lyric") - 1).Name.LocalName);

        var marks = new Dictionary<int, FingerMark>
        {
            [0] = new("C4", 2),
            [1] = new("E4", 0), // no finger at all
            [2] = new("A4", 4), // the score changed under the mark: ignored
        };
        notes = Notes(Fingering.Decorate(Piece, marks, FingeringDisplay.All));
        Assert.Equal(("2", "above", null), FingerOf(notes[0]));
        Assert.Equal((null, null, null), FingerOf(notes[1]));
        Assert.Null(notes[1].Element("notations"));
        Assert.Equal(("5", "above", Fingering.SuggestionColor), FingerOf(notes[2]));
    }

    [Fact]
    public void TurnedOffNoFingeringIsLeftAndIdsStayTheSame()
    {
        var on = Fingering.Decorate(Piece, null, FingeringDisplay.All);
        var off = Fingering.Decorate(Piece, null, FingeringDisplay.Off);
        Assert.Empty(XDocument.Parse(off).Descendants("fingering"));
        var ids = Notes(on).Select(n => (string?)n.Attribute("id")).ToList();
        Assert.Equal(["pcn1", "pcn2", "pcn3", "pcn4"], ids);
        Assert.Equal(ids, Notes(off).Select(n => (string?)n.Attribute("id")));
        Assert.Equal(2, Fingering.NoteOf(on, "pcn3")?.Index);
        Assert.Equal("G4", Fingering.NoteOf(on, "pcn3")?.Pitch);
        Assert.NotNull(Fingering.NoteOf(on, "pcn3")?.Shown);
        Assert.Null(Fingering.NoteOf(off, "pcn3")?.Shown);
        Assert.Null(Fingering.NoteOf(on, "nope"));
    }

    private static string Measures(string body) => $"""
        <score-partwise version="4.0"><part-list><score-part id="P1"><part-name>P</part-name></score-part></part-list>
        <part id="P1"><measure number="1"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time><staves>2</staves></attributes>
        {body}
        </measure></part></score-partwise>
        """;

    private static string N(string step, int octave, int staff = 1, string extra = "") =>
        $"<note><pitch><step>{step}</step><octave>{octave}</octave></pitch><duration>1</duration><staff>{staff}</staff>{extra}</note>";

    private static string Chord(string step, int octave) =>
        $"<note><chord/><pitch><step>{step}</step><octave>{octave}</octave></pitch><duration>1</duration><staff>2</staff></note>";

    private static List<string?> Shown(string xml) => [.. Notes(xml).Select(n => FingerOf(n).Finger)];

    [Fact]
    public void KeyNotesSuggestOnlyAtAHandsStartAfterARestAndWhereItMoves()
    {
        // Right hand: C D (rest) E, then a leap to C6; left hand: one C-E-G chord.
        var xml = Measures(N("C", 4) + N("D", 4) + "<note><rest/><duration>1</duration><staff>1</staff></note>" + N("E", 4)
            + "</measure><measure number=\"2\">" + N("C", 6)
            + "<backup><duration>1</duration></backup>"
            + N("C", 3, 2) + Chord("E", 3) + Chord("G", 3));
        Assert.Equal(["1", "2", null, "3", "1", "5", "3", "1"], Shown(Fingering.Decorate(xml, null, FingeringDisplay.All)));
        // C4 starts the hand, D4 stays under the hand, E4 follows a rest, C6 is a shift; the chord shows only its bottom.
        Assert.Equal(["1", null, null, "3", "1", "5", null, null], Shown(Fingering.Decorate(xml, null, FingeringDisplay.KeyNotes)));
        Assert.All(Shown(Fingering.Decorate(xml, null, FingeringDisplay.Off)), Assert.Null);
    }

    [Fact]
    public void KeyNotesOnASharedLetterMarkTheOuterMidiPitch()
    {
        static string P(string step, int alter, int octave, int staff, bool chord) =>
            $"<note>{(chord ? "<chord/>" : "")}<pitch><step>{step}</step><alter>{alter}</alter><octave>{octave}</octave></pitch><duration>1</duration><staff>{staff}</staff></note>";

        // Right hand A4 C5 C#5: the top is C#5 though C5 comes first; left hand C#3 C3 E3: the bottom is C3 though C#3 comes first.
        var xml = Measures(P("A", 0, 4, 1, false) + P("C", 0, 5, 1, true) + P("C", 1, 5, 1, true)
            + "<backup><duration>1</duration></backup>"
            + P("C", 1, 3, 2, false) + P("C", 0, 3, 2, true) + P("E", 0, 3, 2, true));
        var shown = Shown(Fingering.Decorate(xml, null, FingeringDisplay.KeyNotes));
        Assert.Equal([null, null, "3", null, "3", null], shown);
    }
    [Fact]
    public void KeyNotesInAScaleAreWhereTheThumbPassesUnder()
    {
        var xml = Measures(string.Concat("CDEF".Select(s => N(s.ToString(), 4)))
            + "</measure><measure number=\"2\">" + string.Concat("GAB".Select(s => N(s.ToString(), 4))) + N("C", 5));
        Assert.Equal(["1", "2", "3", "1", "2", "3", "4", "5"], Shown(Fingering.Decorate(xml, null, FingeringDisplay.All)));
        Assert.Equal(["1", null, null, "1", null, null, null, null], Shown(Fingering.Decorate(xml, null, FingeringDisplay.KeyNotes)));
    }

    [Fact]
    public void KeyNotesAlsoStartAtASlurAndRestsGraceAndCueNotesAreSilent()
    {
        // C4 D4 E4 F4 lie in one hand position; the slur starting on E4 makes it a phrase start.
        var slur = Measures(N("C", 4) + N("D", 4) + N("E", 4, extra: "<notations><slur type=\"start\"/></notations>") + N("F", 4));
        Assert.Equal(["1", null, "3", null], Shown(Fingering.Decorate(slur, null, FingeringDisplay.KeyNotes)));

        // E4 follows a cue note and F4 a rest and a grace note: none of them sounds, so both start again.
        var silent = Measures(N("C", 4)
            + "<note><cue/><pitch><step>D</step><octave>4</octave></pitch><duration>1</duration><staff>1</staff></note>"
            + N("E", 4) + "<note><rest/><duration>1</duration><staff>1</staff></note>"
            + "</measure><measure number=\"2\">"
            + "<note><grace/><pitch><step>G</step><octave>4</octave></pitch><staff>1</staff></note>" + N("F", 4));
        Assert.Equal(["1", null, "3", null, null, "4"], Shown(Fingering.Decorate(silent, null, FingeringDisplay.KeyNotes)));
    }

    [Fact]
    public void TheScoresAndTheUsersFingersShowOnEveryNoteAndOnlyOnce()
    {
        // The score fingers the second note twice (a substitution written as two marks); the user marks the third.
        var xml = Measures(N("C", 4) + N("D", 4, 1, "<notations><technical><fingering>2</fingering><fingering>1</fingering></technical></notations>")
            + N("E", 4) + N("F", 4));
        var marks = new Dictionary<int, FingerMark> { [2] = new("E4", 4) };
        var notes = Notes(Fingering.Decorate(xml, marks, FingeringDisplay.KeyNotes));
        Assert.Equal(["1", "2", "4", null], notes.Select(n => FingerOf(n).Finger));
        Assert.All(notes, n => Assert.True(n.Descendants("fingering").Count() <= 1));
        Assert.Null(FingerOf(notes[1]).Color);
        Assert.Null(FingerOf(notes[2]).Color);
    }

    [Fact]
    public void MarksAreKeptPerPieceAcrossASaveAndLoad()
    {
        var file = Path.Combine(Path.GetTempPath(), $"pc-fingers-{Guid.NewGuid():N}", "fingering.json");
        try
        {
            Assert.Empty(FingerMarks.Load(file).Of("twinkle"));
            var marks = FingerMarks.Empty();
            marks.Set("twinkle", 0, "C4", 2);
            marks.Set("twinkle", 3, "G4", 0);
            marks.Set("imported:a.musicxml", 1, "D5", 4);
            marks.Set("imported:a.musicxml", 1, "D5", null);
            marks.Save(file);

            var back = FingerMarks.Load(file);
            Assert.Equal(new Dictionary<int, FingerMark> { [0] = new("C4", 2), [3] = new("G4", 0) }, back.Of("twinkle"));
            Assert.Empty(back.Of("imported:a.musicxml"));
            Assert.DoesNotContain("imported:a", File.ReadAllText(file), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Fact]
    public void UnusableMarksInTheFileAreLeftOut()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{"pieces": {"p": {"0": {"pitch": "C4", "finger": 9}, "x": {"pitch": "C4", "finger": 1}, "2": {"pitch": "E4", "finger": 3}, "3": [], "4": "C4", "5": null}, "q": []}}""");
            Assert.Equal(new Dictionary<int, FingerMark> { [2] = new("E4", 3) }, FingerMarks.Load(file).Of("p"));
            Assert.Empty(FingerMarks.Load(file).Of("q"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"marks\"")]
    [InlineData("null")]
    [Trait("Regression", "#144")]
    public void AFileThatIsNotAnObjectIsReportedAsUnreadable(string json)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, json);
            Assert.ThrowsAny<System.Text.Json.JsonException>(() => FingerMarks.Load(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
