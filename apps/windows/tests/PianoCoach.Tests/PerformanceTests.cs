using PianoCoach.Practice;

namespace PianoCoach.Tests;

/// <summary>Performance simulation (P20, docs/ux.md "Performance"): its tempo, History entry and take.</summary>
public sealed class PerformanceTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 12, 18, 5, 0, TimeSpan.Zero);

    private static PieceSettings Settings(int tempo, bool ladder = false, string hands = "Both", bool section = false) =>
        new(hands, section, 2, 1, 3, tempo, true, ladder, false, false);

    [Fact]
    public void APerformancePlaysAtThePiecesTargetTempo()
    {
        Assert.Equal(100, Performance.TempoPercent(null)); // never practised
        Assert.Equal(75, Performance.TempoPercent(Settings(75)));
        Assert.Equal(90, Performance.TempoPercent(Settings(90, ladder: true, hands: "Left", section: true))); // the ladder's target
        Assert.Equal(120, Performance.TempoPercent(Settings(130)));
        Assert.Equal(50, Performance.TempoPercent(Settings(40)));
    }

    [Fact]
    public void APerformanceIsATempoEntryOfTheWholePieceWithItsTake()
    {
        var s = new TempoSession([new PracticeEvent(1, 1, [60], 0), new PracticeEvent(2, 1, [62], 4), new PracticeEvent(3, 1, [64], 8)], null, 120, 90, 0);
        s.Start(0);
        var unfinished = s.Report(0);
        s.Play(60, (long)s.Due(0));
        s.Play(61, (long)s.Due(1)); // a wrong note in measure 2
        s.Play(62, (long)s.Due(1) + 10);
        s.Play(64, (long)s.Due(2));
        var report = s.Report((long)s.Due(2) + 1000);

        Assert.Null(PracticeHistory.FromPerformance("p", "bundled:a", "A", 90, unfinished, At, "take1"));
        var e = PracticeHistory.FromPerformance("p", "bundled:a", "A", 90, report, At, "take1")!;
        Assert.True(e.Performance);
        Assert.Equal("take1", e.TakeId);
        Assert.Equal(("Both", (Section?)null, 90, PracticeMode.Tempo), (e.Hands, e.Section, e.TempoPercent, e.Mode));
        Assert.Null(e.Ladder);
        Assert.Equal([new MeasureMistakes(2, 1)], e.MeasureMistakes);
        Assert.Equal(Stars.For(PracticeHistory.FromTempo("t", "bundled:a", "A", "Both", null, 90, report, At)!), Stars.For(e));
        Assert.True(Stars.For(e) > 0);
        Assert.True(PracticeHistory.IsValid(e));

        // A performance is never a ladder record or a part of the piece; a take id belongs to a performance only.
        Assert.False(PracticeHistory.IsValid(e with { Ladder = new LadderRecord(90, [], null, false, 1) }));
        Assert.False(PracticeHistory.IsValid(e with { Hands = "Right" }));
        Assert.False(PracticeHistory.IsValid(e with { Section = new Section(1, 2) }));
        Assert.False(PracticeHistory.IsValid(e with { Rhythm = true, MeasureMistakes = [] }));
        Assert.False(PracticeHistory.IsValid(e with { Performance = false }));
        Assert.False(PracticeHistory.IsValid(e with { TakeId = " " }));

        var none = PracticeHistory.FromPerformance("q", "bundled:a", "A", 90, report, At.AddMinutes(1), null)!;
        var tempo = PracticeHistory.FromTempo("t", "bundled:a", "A", "Both", null, 90, report, At.AddMinutes(-1))!;
        var text = PracticeHistory.Encode([e, none, tempo]);
        var read = PracticeHistory.Decode(text);
        Assert.Equal([(true, (string?)null), (true, "take1"), (false, null)], read.Select(r => (r.Performance, r.TakeId)));
        Assert.Equal(2, text.Split("\"performance\"", StringSplitOptions.None).Length - 1); // only written when set
    }

    [Fact]
    public void APerformanceTakeIsKeptWhileThereIsRoomAndRoundTrips()
    {
        static Take Take(string id, int minutes, bool kept) =>
            new(id, "bundled:a", At.AddMinutes(minutes), "Both", null, 90, 0.9, kept,
                [new TakeEvent(0, TakeEventKind.On, 60, 80), new TakeEvent(500, TakeEventKind.Off, 60)]);

        var perf = Take("perf", 30, false);
        var nineteen = Enumerable.Range(1, 19).Select(i => Take($"k{i}", i, true)).ToList();
        var kept = Takes.AsPerformance(perf, [.. nineteen, perf]);
        Assert.True(kept.Performance);
        Assert.True(kept.Kept); // room for one more kept take
        var full = Takes.AsPerformance(perf, [.. nineteen, Take("k20", 20, true)]);
        Assert.True(full.Performance);
        Assert.False(full.Kept); // 20 kept already: saved as a recent take

        var plain = Take("plain", 1, false);
        var text = TakeFile.Encode([kept, plain]);
        var read = TakeFile.Decode(text);
        Assert.Equal([true, false], read.Select(t => t.Performance));
        Assert.Equal(kept.Events, read[0].Events);
        Assert.Equal(kept with { Events = read[0].Events }, read[0]);
        Assert.Equal(1, text.Split("\"performance\"", StringSplitOptions.None).Length - 1); // only written when set
        Assert.Equal(["plain"], TakeFile.Decode(text.Replace("\"performance\":true", "\"performance\":1", StringComparison.Ordinal)).Select(t => t.Id));
    }
}
