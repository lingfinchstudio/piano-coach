using PianoCoach.Practice;
using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>
/// The user's report "playing gets no response, it never moves on" (app log 2026-12-26). It replays the session in the
/// log: Jasmine Flower, wait mode, both hands, a demo that pauses and resumes the practice, then exactly the on-screen
/// key presses the log records. The practice must take each one and move on. The piano itself delivered no note at all
/// (no "Input" line in the log), which is a different stage (MIDI arriving), covered by the input tests.
/// </summary>
public class UserNoInputTests
{
    // "On-screen key" lines from the log, in order (seconds after 14:56:52, the first press).
    private static readonly (double At, string Note)[] OnScreenPresses =
    [
        (0.0, "C3"), (0.9, "G3"), (1.7, "E4"), (2.9, "B2"), (3.3, "D3"), (3.6, "D3"), (3.9, "F3"), (4.2, "F3"), (4.5, "G3"),
        (4.7, "A3"), (5.0, "B3"), (5.2, "C4"), (5.4, "C4"), (5.8, "D4"), (6.0, "D4"), (6.2, "E4"), (6.5, "E4"), (6.6, "E4"),
        (6.9, "F4"), (7.2, "G4"), (57.0, "A4"), (58.0, "G3"), (58.9, "C3"),
        // 14:58:25–48: a sweep over the low keys (all wrong), then C5, C5, A4; 14:59:31–34: C3, G3, G4.
        (92.6, "A1"), (93.4, "B1"), (93.8, "C2"), (94.2, "A1"), (94.5, "E1"), (95.2, "F1"), (97.6, "G1"), (98.9, "B3"), (100.1, "A0"),
        (101.1, "B1"), (101.6, "D3"), (101.8, "B3"), (102.2, "A4"), (102.6, "F4"), (102.9, "B3"), (103.1, "F3"), (103.5, "G2"),
        (103.9, "F1"), (104.7, "B0"), (105.1, "A0"), (107.7, "B0"), (108.4, "C1"), (108.9, "D1"), (109.5, "E1"), (110.4, "F1"),
        (110.8, "G1"), (111.3, "F1"), (111.7, "E1"), (112.2, "F1"), (112.5, "F1"), (112.9, "G1"), (113.5, "A1"), (113.9, "B1"),
        (114.3, "C2"), (114.5, "E2"), (114.9, "G2"), (115.0, "B2"), (115.2, "F3"), (115.6, "C5"), (116.9, "C5"), (118.5, "A4"),
        (158.3, "C3"), (159.7, "G3"), (161.5, "G4"),
    ];

    private static List<PracticeEvent> Jasmine(Hands hands)
    {
        var xml = File.ReadAllText(Path.Combine(FixtureTests.FixturesDir, "library", "scores", "jasmine-flower.musicxml"));
        var performance = PerformanceScore.TryParse(xml) ?? throw new InvalidDataException("jasmine-flower");
        return [.. performance.Events(hands).Select(e => new PracticeEvent(
            e.Measure, e.Beat, e.Pitches, e.Quarter, e.Occurrence, e.Graces, e.Ornaments, e.Arpeggio))];
    }

    private static int Pitch(string name)
    {
        var steps = new Dictionary<char, int> { ['C'] = 0, ['D'] = 2, ['E'] = 4, ['F'] = 5, ['G'] = 7, ['A'] = 9, ['B'] = 11 };
        return (int.Parse(name[1..], System.Globalization.CultureInfo.InvariantCulture) + 1) * 12 + steps[name[0]];
    }

    [Fact]
    public void TheFirstEventIsTheChordTheUserPressed()
    {
        var first = Jasmine(Hands.Both)[0];
        Assert.Equal(new[] { Pitch("C3"), Pitch("G3"), Pitch("E4") }.Order(), first.Pitches.Order());
    }

    [Fact]
    public void AfterTheDemoTheUsersOnScreenPressesAdvanceTheCursor()
    {
        var events = Jasmine(Hands.Both);
        var session = new PracticeSession(events);
        // 14:55:12 demo started (practice paused), 14:55:59 demo ended (resumed); the presses follow from 14:56:52.
        session.Pause(3_000);
        Assert.Equal("the practice is paused", PracticeInputGate.WhyIgnored(false, false, true, session.Paused, session.Finished));
        Assert.Equal(GradeResult.Ignored, session.Play(Pitch("C3"), 4_000));
        session.Resume(50_000);
        Assert.Null(PracticeInputGate.WhyIgnored(false, false, true, session.Paused, session.Finished));

        var indexAfter = new List<int>();
        foreach (var (at, note) in OnScreenPresses)
        {
            session.Play(Pitch(note), 100_000 + (long)(at * 1000));
            indexAfter.Add(session.CurrentIndex);
        }

        // C3, G3, E4 complete the first chord: the cursor moves on at the third press.
        Assert.Equal([0, 0, 1], indexAfter.Take(3));
        // Every later chord the user pressed was the one under the cursor then (the cursor showed it): E4 (index 1),
        // G4 (2), A4 + G3 + C3 (3), C5 (4), C5 (5), A4 (6), and G4 + G3 + C3 opens measure 3 (7).
        Assert.Equal(new[] { Pitch("A4"), Pitch("G3"), Pitch("C3") }.Order(), events[3].Pitches.Order());
        Assert.Equal(new[] { Pitch("G4"), Pitch("G3"), Pitch("C3") }.Order(), events[7].Pitches.Order());
        Assert.Equal(4, indexAfter[22]);
        Assert.Equal(8, session.CurrentIndex);
        Assert.Equal(3, session.CurrentEvent.Measure);
    }

    [Theory]
    [InlineData(true, false, true, false, false, "a demo is playing")]
    [InlineData(false, true, true, false, false, "a score is loading")]
    [InlineData(false, false, false, false, false, "no practice is running")]
    [InlineData(false, false, true, true, false, "the practice is paused")]
    [InlineData(false, false, true, false, true, "the practice is finished")]
    [InlineData(false, false, true, false, false, null)]
    public void TheGateNamesWhyANoteIsIgnored(bool demo, bool loading, bool practice, bool paused, bool finished, string? why) =>
        Assert.Equal(why, PracticeInputGate.WhyIgnored(demo, loading, practice, paused, finished));
}
