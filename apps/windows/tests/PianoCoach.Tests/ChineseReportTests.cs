using System.Text.RegularExpressions;
using PianoCoach.App;
using PianoCoach.Input;
using PianoCoach.Practice;

namespace PianoCoach.Tests;

/// <summary>
/// The composed reports and summaries (<see cref="ReportWriter"/>) and every other UI string in Chinese
/// (docs/ux.md Language): no English words, only an explicit list of names, units and note names.
/// </summary>
public partial class ChineseReportTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 14, 5, 0, TimeSpan.Zero);

    /// <summary>Latin words a composed Chinese report may contain: units, MIDI and the note names' letters.</summary>
    private static readonly HashSet<string> ReportWords = ["BPM", "ms", "MIDI", "A", "B", "C", "D", "E", "F", "G"];

    /// <summary>
    /// Product decision for #472: a Chinese UI string may be Latin only if all of it is one of these: note names, BPM,
    /// ms, MIDI, MusicXML, product and device names, the About screen's components and their licence identifiers.
    /// </summary>
    private static readonly string[] AllowedNames =
    [
        "Piano Coach", "Roland FP-10", "MuseScore", "Audiveris", "MusicXML", "MIDI", "BPM", "ms",
        "Verovio", "Windows App SDK (WinUI 3)", "Win2D", ".NET runtime", "Salamander Grand Piano V3", "NAudio", "NVorbis",
        "Microsoft GS Wavetable Synth", "Windows", "GNU LGPL-3.0-or-later", "MIT", "CC BY 3.0", "CC0 1.0", "Public Domain Mark 1.0",
    ];

    public static TheoryData<string, string> Reports()
    {
        var zh = new ReportWriter(true);
        var data = new TheoryData<string, string>();
        foreach (var (name, text) in Rendered(zh))
        {
            data.Add(name, text);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Reports))]
    public void ChineseReportHasNoEnglishWords(string name, string text)
    {
        Assert.True(HasChinese(text), $"{name}: {text}");
        var words = LatinWord().Matches(text).Select(m => m.Value).Where(w => !ReportWords.Contains(w)).ToList();
        Assert.True(words.Count == 0, $"{name} has {string.Join(", ", words)}: {text}");
    }

    [Fact]
    public void ChineseReportsDoNotMixGradeWords()
    {
        var zh = new ReportWriter(true);
        var grades = Enum.GetValues<TempoGrade>().Select(zh.GradeName)
            .Concat(Enum.GetValues<TempoGrade>().Select(g => zh.RhythmDot(g, 12, 1)));
        Assert.All(grades, g => Assert.DoesNotMatch(LatinWord(), g.Replace("ms", "", StringComparison.Ordinal)));
    }

    [Fact]
    public void EnglishReportsKeepTheirWording()
    {
        var en = new ReportWriter(false);
        var row = new RhythmMeasure(5, 2, [new BeatMark(0, 1, TempoGrade.OnTime, 3), new BeatMark(1, 2, TempoGrade.Early, -80), new BeatMark(2, 3, TempoGrade.Missed, null)], 1);

        Assert.Equal("m5 (2nd time): beat 1 on time +3 ms, beat 2 early -80 ms, beat 3 missed; 1 extra tap", en.RhythmRow(row));
        Assert.Equal("measure 5 (3rd time)", en.MeasureLabel(5, 3));
        Assert.Equal("F# minor", en.KeyName("F# minor"));
        Assert.Equal("D major scale · 2 octaves", en.ScaleTitle(Scales.Majors.First(k => k.Name == "D major"), 2));
        Assert.Equal("Whole piece · both hands · 90 % (♩ = 108)", en.PerformSetup(90, 108));
        Assert.Equal("第 5 小节（第 3 遍）", new ReportWriter(true).MeasureLabel(5, 3));
    }

    /// <summary>
    /// Every UI string in Chinese: the whole string table, the library messages, the lost piano's notice, every composed
    /// report and the About screen. A string with Latin words and no Chinese fails unless all of it is an allowed name.
    /// </summary>
    [Fact]
    public void EveryChineseUiStringWithEnglishWordsHasChinese()
    {
        var texts = Strings.Table.Select(e => ($"Strings.{e.Key}", e.Value.Zh))
            .Concat(Strings.Messages.Select((m, i) => ($"Messages[{i}]", m.Zh)))
            .Concat([("LossNotice", PianoOut.LossNotice("Roland FP-10", true, null, ZhLossNotice()))])
            .Concat(Rendered(new ReportWriter(true)))
            .Concat(ThirdPartyNotices.Components.SelectMany(c => new[]
            {
                ($"About.{c.Name}.Use", ThirdPartyNotices.UseText(c, true)),
                ($"About.{c.Name}.License", ThirdPartyNotices.LicenseText(c, true)),
                ($"About.{c.Name}.Name", ThirdPartyNotices.NameText(c, true)),
            }).Where(t => !ThirdPartyNotices.BundledScores.Any(s => t.Item1 == $"About.{s.Title}.Name")));

        var english = texts
            .Where(t => !HasChinese(t.Item2) && LatinWord().IsMatch(Allowed(t.Item2)))
            .Select(t => $"{t.Item1}: {t.Item2}")
            .ToList();
        Assert.Empty(english);
    }

    [Fact]
    public void EveryComponentUseHasAString()
    {
        var missing = ThirdPartyNotices.Components
            .Where(c => !ThirdPartyNotices.BundledScores.Any(s => s.Title == c.Name))
            .Select(c => ThirdPartyNotices.UseKey(c.Name))
            .Where(k => !Strings.Table.ContainsKey(k))
            .ToList();
        Assert.Empty(missing);
        Assert.All(ThirdPartyNotices.Components, c => Assert.Equal(c.Use, ThirdPartyNotices.UseText(c, false)));
    }

    private static LossNoticeText ZhLossNotice() =>
        new(Strings.Get("NLossGone", true), Strings.Get("NLossDemo", true), Strings.Get("NLossUnconfirmed", true), Strings.Get("NLossContinue", true));

    /// <summary>The text without placeholders, note names and allowed names.</summary>
    private static string Allowed(string text)
    {
        var rest = PlaceholderPattern().Replace(text, "");
        rest = AllowedNames.Aggregate(rest, (s, n) => s.Replace(n, "", StringComparison.Ordinal));
        return NoteName().Replace(rest, "");
    }

    /// <summary>Each composed text in one language, rendered from library data with Chinese titles.</summary>
    private static IEnumerable<(string Name, string Text)> Rendered(ReportWriter w)
    {
        var timing = new TempoTiming(8, 2, 1, 1, 12.4, 30.2);
        var grades = new List<TempoGradeRecord>
        {
            new(0, 1, 1, TempoGrade.OnTime, 3),
            new(1, 1, 2, TempoGrade.Early, -80),
            new(2, 2, 1, TempoGrade.Late, 65),
            new(3, 2, 2, TempoGrade.Missed, null),
        };
        var tempo = new TempoReport(12, 11, 9, 0.82, 2, 61_000, true, grades, timing,
            [new TempoWrongNote(1, 1, 2, [60, 64], 61)], [new MeasureErrors(1, 2), new MeasureErrors(2, 1)], [0, 1, 0, 0]);
        var practice = new PracticeReport(12, 12, 10, 0.83, 3, 95_000, 2, true, true,
            [new PassSummary(0, true), new PassSummary(1, false), new PassSummary(3, false)],
            [new WrongNote(2, 4, 3, 1.5, [62], 63)], [new MeasureErrors(3, 3)]);
        var ladder = new TempoLadder(75);
        ladder.Record(true);
        ladder.Record(true);
        var row = new RhythmMeasure(5, 2, [new BeatMark(0, 1, TempoGrade.OnTime, 3), new BeatMark(1, 2, TempoGrade.Early, -80), new BeatMark(2, 3, TempoGrade.Missed, null)], 2);
        var dMajor = Scales.Majors.First(k => k.Name == "D major");
        var fSharpMinor = Scales.Minors.First(k => k.Name.StartsWith('F'));
        var history = Entries(dMajor).ToList();
        var reads = new SightReads();
        var token = reads.Begin("mia");
        var loaded = new SightReads();
        loaded.Succeeded(loaded.Begin("mia"), "mia", SightData.Empty);
        var failed = new SightReads();
        failed.Fail(failed.Begin("mia"), "mia");
        var record = new SightRecord(At, 2, "x", 10, 8, 1, 1, 2, 20);
        var profile = new Profile("mia", "小米", "🎹", 20);
        var today = DateOnly.FromDateTime(At.UtcDateTime);

        yield return ("PracticeReport", w.PracticeReportText(practice));
        yield return ("TempoReport", w.TempoReportText(tempo));
        yield return ("RhythmReport", w.RhythmReportText(tempo));
        yield return ("RhythmRow", w.RhythmRow(row));
        yield return ("RhythmRowOnce", w.RhythmRow(row with { Occurrence = 1, ExtraTaps = 1 }));
        foreach (var g in Enum.GetValues<TempoGrade>())
        {
            yield return ($"RhythmDot.{g}", w.RhythmDot(g, g == TempoGrade.Missed ? null : 12, 2.5));
            yield return ($"Grade.{g}", w.GradeName(g));
        }

        yield return ("LadderProgress", w.LadderProgress(ladder));
        yield return ("LadderReport", w.LadderReportText(ladder, [tempo, tempo]));
        yield return ("LadderReportNotReached", w.LadderReportText(new TempoLadder(75), []));
        yield return ("SightReport", w.SightReportText(tempo));
        yield return ("SightTitle", w.SightTitle(2));
        yield return ("SightCardReading", w.SightCard(reads, []));
        yield return ("SightCardNew", w.SightCard(loaded, []));
        yield return ("SightCardLast", w.SightCard(loaded, [record]));
        yield return ("SightCardFailed", w.SightCard(failed, []));
        foreach (var (e, i) in history.Select((e, i) => (e, i)))
        {
            yield return ($"HistoryRow[{i}]", w.HistoryRowText(e));
        }

        yield return ("ProfileProgress", w.ProfileProgressText(profile, history, today, TimeZoneInfo.Utc));
        yield return ("ProfileProgressEmpty", w.ProfileProgressText(profile, [], today, TimeZoneInfo.Utc));
        TakeEvent[] events = [new(0, TakeEventKind.On, 60, 80), new(41_000, TakeEventKind.Off, 60)];
        yield return ("TakeTempo", w.TakeText(new Take("t1", "s", At, "Right", new Section(3, 6), 80, 0.92, true, events)));
        yield return ("TakeWait", w.TakeText(new Take("t2", "s", At, "Both", null, null, 0.9, false, events)));
        yield return ("TakePerformance", w.TakeText(new Take("t3", "s", At, "Left", new Section(3, 3), 90, 0.9, false, events, Performance: true)));
        yield return ("PerformSetup", w.PerformSetup(90, 108));
        yield return ("PerformSetupNoBpm", w.PerformSetup(90, null));
        yield return ("KeyMajor", w.KeyName("C major"));
        yield return ("KeyMinor", w.KeyName("F♯ minor"));
        yield return ("ScaleTitle", w.ScaleTitle(dMajor, 1));
        yield return ("ScaleTitleMinor", w.ScaleTitle(fSharpMinor, 2));
        yield return ("ScalesLastLine", w.ScalesLastLine(history) ?? "");
        yield return ("ImportFacts", w.ImportFacts("4/4", "C major", 16, 64, 60));
        yield return ("OmrPart", w.OmrPart(2));
        yield return ("OmrScore", w.OmrPart(0));
        yield return ("Measures", w.Measures(["3", "9"]));
        yield return ("MeasureLabel", w.MeasureLabel(5, 1));
        yield return ("MeasureLabelRepeat", w.MeasureLabel(5, 2));
        yield return ("KeyMap", KeysRemoved(w.KeyMap(60)));
        _ = token;
    }

    /// <summary>The computer keyboard's letters are key caps, not words: the rest of the key map must be Chinese.</summary>
    private static string KeysRemoved(string keyMap)
    {
        var keys = ComputerKeyboard.NoteKeys.Select(k => k.Key).Append(ComputerKeyboard.OctaveDown).Append(ComputerKeyboard.OctaveUp);
        return keys.Aggregate(keyMap, (s, k) => Regex.Replace(s, $@"(?<![A-Za-z]){k}(?![A-Za-z0-9])", ""));
    }

    private static IEnumerable<HistoryEntry> Entries(ScaleKey scale)
    {
        HistoryEntry Entry(string id, PracticeMode mode = PracticeMode.Wait, int? tempo = null, string hands = "Both", bool goal = false) =>
            new(id, "song", "小星星", mode, hands, new Section(3, 6), null, tempo, 4, 2, goal, 0.9, 1,
                mode == PracticeMode.Tempo ? new TimingCounts(8, 2, 1, 1) : null, 95_000, At);

        yield return Entry("wait");
        yield return Entry("goal", goal: true) with { Section = null };
        yield return Entry("tempo", PracticeMode.Tempo, 80, "Right");
        yield return Entry("ladder", PracticeMode.Tempo, 60) with
        {
            Ladder = new LadderRecord(75, [new LadderStep(1, 45, 2, 2), new LadderStep(2, 53, 1, 0)], 45, false, 2),
        };
        yield return Entry("ladder0", PracticeMode.Tempo, 45) with { Ladder = new LadderRecord(75, [new LadderStep(1, 45, 2, 0)], null, false, 1) };
        yield return Entry("chunks") with { Chunks = new ChunksRecord([new ChunkStepRecord(1, 1, 2, 2, 1)], false) };
        yield return Entry("hands", hands: "Left") with { HandsInTurn = new HandsInTurnRecord([new HandStageRecord(1, "Right", 3, 2)], false) };
        yield return Entry("rhythm", PracticeMode.Tempo, 70) with { Rhythm = true, EvennessMs = 18 };
        yield return Entry("performance", PracticeMode.Tempo, 90) with { Performance = true };
        yield return Entry("scale", PracticeMode.Tempo, 60) with
        {
            ScoreId = Scales.Id(scale, 2),
            ScoreTitle = "D 大调音阶",
            FinishedAt = At.AddMinutes(5),
            Ladder = new LadderRecord(80, [new LadderStep(1, 48, 1, 1)], 48, false, 1),
        };
    }

    private static bool HasChinese(string text) => ChineseCharacter().IsMatch(text);

    [GeneratedRegex(@"\p{IsCJKUnifiedIdeographs}")]
    private static partial Regex ChineseCharacter();

    [GeneratedRegex("[A-Za-z]+")]
    private static partial Regex LatinWord();

    [GeneratedRegex(@"\{\d+(?:[:,][^}]*)?\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"\b[A-G](?:#|b|♯|♭)?\d*\b")]
    private static partial Regex NoteName();
}
