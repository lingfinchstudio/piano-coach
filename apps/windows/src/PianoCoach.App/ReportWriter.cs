using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PianoCoach.Input;
using PianoCoach.Practice;

namespace PianoCoach.App;

/// <summary>
/// The app's composed reports and summaries (practice, tempo, rhythm, ladder and sight-reading reports, history and
/// take rows, profile progress, scale and sight-reading cards) in one language, every word from <see cref="Strings"/>.
/// Only library data goes in, so each text can be rendered in either language by the tests.
/// </summary>
internal sealed partial class ReportWriter(bool chinese)
{
    /// <summary>The texts in the app language.</summary>
    public static ReportWriter Current { get; } = new(Strings.Chinese);

    private static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    private string Get(string key) => Strings.Get(key, chinese);

    private string Format(string key, params object?[] args) => Strings.Format(chinese, key, args);

    /// <summary>"C4", "F#5": a MIDI pitch's name, the same in both languages.</summary>
    public static string NoteName(int pitch) => NoteNames[pitch % 12] + (pitch / 12 - 1);

    private static string Notes(IEnumerable<int> pitches) => string.Join(" ", pitches.Select(NoteName));

    private static string Bar(int errors) => new('■', Math.Min(errors, 20));

    /// <summary>"On time", "Early", "Late" or "Missed".</summary>
    public string GradeName(TempoGrade grade) => Get(grade switch
    {
        TempoGrade.OnTime => "OnTime",
        TempoGrade.Early => "Early",
        TempoGrade.Late => "Late",
        _ => "Missed",
    });

    /// <summary>A grade inside a report line: "on time", "early", "late" or "missed".</summary>
    private string GradeInLine(TempoGrade grade) => Get(grade switch
    {
        TempoGrade.OnTime => "RpGradeOnTime",
        TempoGrade.Early => "RpGradeEarly",
        TempoGrade.Late => "RpGradeLate",
        _ => "RpGradeMissed",
    });

    private string Offset(double? offsetMs) => offsetMs is { } o ? Format("RpOffsetMs", o) : "";

    /// <summary>"measure 5", or "measure 5 (2nd time)" when repeats play it again (R8).</summary>
    public string MeasureLabel(int measure, int occurrence) =>
        occurrence <= 1 ? Format("MsLabel", measure) : Format("MsLabelRepeat", measure, chinese ? occurrence : Ordinal(occurrence));

    private static string Ordinal(int n) =>
        n.ToString(CultureInfo.InvariantCulture) + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    /// <summary>"measure 3, measure 9": measures named by their numbers, as in the score.</summary>
    public string Measures(IEnumerable<string> numbers) => string.Join(Get("RwJoin"), numbers.Select(n => Format("MsLabel", n)));

    /// <summary>The Wait mode report (R4.3).</summary>
    public string PracticeReportText(PracticeReport r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var sb = new StringBuilder();
        sb.AppendLine(Format("RpEvents", r.CompletedEvents, r.FirstTryEvents, r.TotalEvents));
        sb.AppendLine(Format("RpAccuracy", r.Accuracy));
        sb.AppendLine(Format("RpWrong", r.WrongNoteCount));
        sb.AppendLine(Format("RpTime", Durations.Clock(r.ElapsedMs)));
        sb.AppendLine(Format("RpStreak", r.Streak) + (r.GoalReached ? Get("RpGoalReached") : ""));
        if (r.Passes.Count > 0)
        {
            sb.AppendLine(Format("RpPasses", r.Passes.Count, r.Passes.Count(p => p.Clean)));
            foreach (var (number, p) in r.Passes.Select((p, i) => (i + 1, p)).TakeLast(10))
            {
                sb.AppendLine(p.Clean ? Format("RpPassClean", number)
                    : Format(p.WrongNotes == 1 ? "RpPassWrongOne" : "RpPassWrong", number, p.WrongNotes));
            }
        }

        MeasureErrors(sb, r.MeasureErrors);
        if (r.WrongNotes.Count > 0)
        {
            sb.AppendLine().AppendLine(Get("RpLastWrong"));
            foreach (var w in r.WrongNotes.TakeLast(15).Reverse())
            {
                sb.AppendLine(Format("RpPassWrongNote", w.Pass, w.Measure, w.Beat, NoteName(w.Played), Notes(w.Expected)));
            }
        }

        return sb.ToString();
    }

    private void MeasureErrors(StringBuilder sb, IReadOnlyList<MeasureErrors> errors)
    {
        if (errors.Count == 0)
        {
            return;
        }

        sb.AppendLine().AppendLine(Get("RpErrorsByMeasure"));
        foreach (var m in errors.OrderByDescending(m => m.Errors).ThenBy(m => m.Measure))
        {
            sb.AppendLine(Format("RpMeasureBar", m.Measure, Bar(m.Errors), m.Errors));
        }
    }

    private string Timing(int onTime, int early, int late, int missed) => Format("RpTiming", onTime, early, late, missed);

    /// <summary>The Tempo mode report (R6).</summary>
    public string TempoReportText(TempoReport r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var sb = new StringBuilder();
        sb.AppendLine(Format("RpTempoEvents", r.CompletedEvents, r.FirstTryEvents, r.TotalEvents));
        sb.AppendLine(Format("RpAccuracy", r.Accuracy));
        sb.AppendLine(Format("RpWrong", r.WrongNoteCount));
        sb.AppendLine(Format("RpTime", Durations.Clock(r.ElapsedMs)));
        var t = r.Timing;
        sb.AppendLine(Timing(t.OnTime, t.Early, t.Late, t.Missed));
        sb.AppendLine(Format("RpOffset", t.MeanOffsetMs, t.MeanAbsOffsetMs));
        var off = r.Grades.Where(g => g.Grade != TempoGrade.OnTime).ToList();
        if (off.Count > 0)
        {
            sb.AppendLine().AppendLine(Get("RpNotOnTime"));
            foreach (var g in off.TakeLast(15))
            {
                sb.AppendLine(Format("RpOffLine", g.Measure, g.Beat, GradeInLine(g.Grade), Offset(g.OffsetMs)));
            }
        }

        MeasureErrors(sb, r.MeasureErrors);
        if (r.WrongNotes.Count > 0)
        {
            sb.AppendLine().AppendLine(Get("RpLastWrong"));
            foreach (var w in r.WrongNotes.TakeLast(15).Reverse())
            {
                sb.AppendLine(Format("RpWrongNote", w.Measure, w.Beat, NoteName(w.Played), Notes(w.Expected)));
            }
        }

        return sb.ToString();
    }

    /// <summary>The rhythm run report (P6).</summary>
    public string RhythmReportText(TempoReport r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var t = r.Timing;
        var sb = new StringBuilder();
        sb.AppendLine(Format("RpTaps", r.CompletedEvents, r.TotalEvents));
        sb.AppendLine(Timing(t.OnTime, t.Early, t.Late, t.Missed));
        sb.AppendLine(Format("RpOffset", t.MeanOffsetMs, t.MeanAbsOffsetMs));
        sb.AppendLine(Format("RpExtraTaps", r.WrongNoteCount));
        sb.AppendLine(Format("RpTime", Durations.Clock(r.ElapsedMs)));
        return sb.ToString();
    }

    /// <summary>A rhythm dot's tooltip: "Early -40 ms · beat 2.5".</summary>
    public string RhythmDot(TempoGrade grade, double? offsetMs, double beat) => Format("RpDotTip", GradeName(grade), Offset(offsetMs), beat);

    /// <summary>"m5: beat 1 on time +3 ms, beat 2 early -80 ms, beat 3 missed; 1 extra tap" (a rhythm row's accessible name).</summary>
    public string RhythmRow(RhythmMeasure row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var marks = string.Join(Get("RwJoin"), row.Marks.Select(m => Strings.Format(chinese, "RwMark",
            m.Beat.ToString("0.##", CultureInfo.InvariantCulture),
            GradeInLine(m.Grade),
            m.OffsetMs is { } o ? Strings.Format(chinese, "RwOffset", o.ToString("+0;-0;0", CultureInfo.InvariantCulture)) : "")));
        var repeat = row.Occurrence > 1 ? Format("RwRepeat", chinese ? row.Occurrence : Ordinal(row.Occurrence)) : "";
        var extra = row.ExtraTaps > 0 ? Format(row.ExtraTaps == 1 ? "RwExtraOne" : "RwExtra", row.ExtraTaps) : "";
        return Format("RwRow", row.Measure, repeat, marks, extra);
    }

    /// <summary>"Pass 4 · 68 % · step 4 of 5 · " (R11.6).</summary>
    public string LadderProgress(TempoLadder ladder)
    {
        ArgumentNullException.ThrowIfNull(ladder);
        return Format("RpLadderProgress", ladder.Finished ? ladder.Passes : ladder.Passes + 1, ladder.Percent, ladder.Step, TempoLadder.StepCount);
    }

    /// <summary>R11.8: "Reached 68 % of 75 %" or "Not yet reached the first step", then the passes' summed counts.</summary>
    public string LadderReportText(TempoLadder ladder, IReadOnlyList<TempoReport> passes)
    {
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(passes);
        var sb = new StringBuilder();
        var record = ladder.ToRecord();
        sb.AppendLine(record?.Reached is { } r ? Format("RpLadderReached", r, ladder.Target) : Get("RpLadderNotReached"));
        sb.AppendLine(Format("RpLadderPasses", passes.Count, passes.Count(TempoLadder.IsClean)));
        if (record is not null)
        {
            sb.AppendLine(Format("RpLadderSteps", string.Join(" → ", record.Steps.Select(s => Format("RpLadderStep", s.Percent, s.Passes)))));
        }

        var completed = passes.Sum(p => p.CompletedEvents);
        var firstTry = passes.Sum(p => p.FirstTryEvents);
        sb.AppendLine(Format("RpAccuracy", completed == 0 ? 0 : (double)firstTry / completed));
        sb.AppendLine(Format("RpWrong", passes.Sum(p => p.WrongNoteCount)));
        sb.AppendLine(Timing(passes.Sum(p => p.Timing.OnTime), passes.Sum(p => p.Timing.Early), passes.Sum(p => p.Timing.Late), passes.Sum(p => p.Timing.Missed)));
        sb.AppendLine(Format("RpTime", Durations.Clock(passes.Sum(p => p.ElapsedMs))));
        return sb.ToString();
    }

    /// <summary>The sight-reading report: accuracy, the timing line and what is marked on the excerpt.</summary>
    public string SightReportText(TempoReport r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var t = r.Timing;
        var sb = new StringBuilder();
        sb.AppendLine(Format("RpSightAccuracy", r.Accuracy, r.FirstTryEvents, r.TotalEvents));
        sb.AppendLine(Timing(t.OnTime, t.Early, t.Late, t.Missed));
        sb.Append(Format("RpSightMarked", r.WrongPerEvent.Count(w => w > 0), t.Missed));
        return sb.ToString();
    }

    /// <summary>"Sight-reading · Level 2", the report's title.</summary>
    public string SightTitle(int level) => Format("SgTitle", level);

    /// <summary>The sight-reading Home card's line for <paramref name="records"/>.</summary>
    public string SightCard(SightReads reads, IReadOnlyList<SightRecord> records)
    {
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(records);
        var last = records.OrderByDescending(r => r.FinishedAt).FirstOrDefault();
        return reads.Failed ? Get("SgCardFailed")
            : !reads.Loaded ? Get("SgCardReading")
            : last is null ? Format("SgCardNew", reads.Data.Chosen?.Level ?? 1)
            : Format("SgCardLast", Stars.Text(last.Stars), last.Level);
    }

    /// <summary>"m3–6" or "whole score": the part of the piece a session played.</summary>
    private string SessionPart(Section? section) => section is { } s ? Format("HrSection", s.From, s.To) : Get("HrWholeScore");

    /// <summary>"m3", "m3–6" or "whole piece": the part of the piece a take played.</summary>
    private string TakePart(Section? section) =>
        section is { } s ? (s.From == s.To ? Format("TkMeasure", s.From) : Format("HrSection", s.From, s.To)) : Get("TkWholePiece");

    /// <summary>"right hand", "left hand" or "both hands" for "Right", "left", "Both"…</summary>
    private string HandName(string hands) => Get(hands.ToLowerInvariant() switch
    {
        "right" => "HrStageRight",
        "left" => "HrStageLeft",
        _ => "HrStageBoth",
    });

    /// <summary>A history row, also its UI Automation name (R4.4).</summary>
    public string HistoryRowText(HistoryEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var result = e.Ladder is { } l
            ? (l.Reached is { } r ? Format("HrLadderReached", r, l.Target) : Get("HrLadderNotReached")) + Format("HrInPasses", e.Passes, l.Complete ? Get("HrComplete") : "")
            : e.Mode == PracticeMode.Tempo && e.Timing is { } t
            ? Format("HrTiming", t.OnTime, t.Early, t.Late, t.Missed)
            : e.Chunks is { Completed: false } c
            ? Format("HrChunksStopped", c.Steps.Count, e.Passes, e.CleanPasses)
            : e.HandsInTurn is { Completed: false, Stages: [.., var last] }
            ? Format("HrHandsStopped", HandName(last.Hands), e.Passes, e.CleanPasses)
            : e.GoalReached ? Format("HrGoalReached", e.CleanPasses, e.Passes) : Format("HrStopped", e.Passes, e.CleanPasses);
        var mode = e.Performance ? Format("HrPerformance", e.TempoPercent)
            : e.Ladder is not null ? Format("HrLadder", e.TempoPercent)
            : e.Rhythm ? Format("HrRhythm", e.TempoPercent)
            : e.Mode == PracticeMode.Tempo ? Format("HrTempo", e.TempoPercent)
            : e.Chunks is not null ? Get("HrWaitChunks")
            : e.HandsInTurn is not null ? Get("HrWaitHands")
            : Get("Wait");
        var part = SessionPart(e.Section) + (e.Hands == "Both" ? "" : Format("HrHandSuffix", HandName(e.Hands)));
        var evenness = e.EvennessMs is { } ms ? Format("HrEvenness", ms) : "";
        return Format("HrLine", e.FinishedAt.ToLocalTime(), e.ScoreTitle, part, mode, result, evenness, e.Accuracy, e.WrongNotes,
                Get(e.Rhythm ? "HrExtra" : "HrWrong"), Durations.Clock(TimeSpan.FromMilliseconds(e.DurationMs)))
            + (e.Rhythm ? "" : " · " + Stars.Text(Stars.For(e)));
    }

    private string Count(int n, string one, string many) => Format(n == 1 ? one : many, n);

    /// <summary>One profile's practice (W18): totals, today, streak, best stars per song and the latest sessions.</summary>
    public string ProfileProgressText(Profile p, IReadOnlyList<HistoryEntry> entries, DateOnly today, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(p);
        var s = PianoCoach.Practice.ProfileProgress.Summarize(entries, today, zone);
        if (s.Sessions == 0)
        {
            return Format("NNoSessionsYet", p.Name);
        }

        var total = s.Total;
        var lines = new List<string>
        {
            Format("PpHeader", p.Name, Count(s.Sessions, "PpSession", "PpSessions"), (int)total.TotalHours, total.Minutes,
                Math.Floor(s.Today.TotalMinutes), p.DailyGoalMinutes, Count(s.DaysThisWeek, "PpDay", "PpDays"), s.Streak, s.Stars),
            "",
            Get("PpSongs"),
        };
        lines.AddRange(s.Scores.Select(x => Format("PpSong", x.Title, Stars.Text(x.BestStars), Count(x.Sessions, "PpSession", "PpSessions"), x.LastPlayed.ToLocalTime())));
        lines.Add("");
        lines.Add(Format("PpLatest", Count(s.Recent.Count, "PpSession", "PpSessions")));
        lines.AddRange(s.Recent.Select(e => "  " + HistoryRowText(e)));
        return string.Join("\n", lines);
    }

    /// <summary>
    /// "2026-12-09 14:05 · m3–6 · right hand · Tempo 80% · 92% · 0:41", a take's row and its UI Automation name; a
    /// performance's take says "Performance" instead of its mode.
    /// </summary>
    public string TakeText(Take t)
    {
        ArgumentNullException.ThrowIfNull(t);
        var mode = t.Performance ? Get("Performance") : t.TempoPercent is { } p ? Format("HrTempo", p) : Get("Wait");
        return (t.Kept ? "★ " : "") + Format("TkLine", t.RecordedAt.ToLocalTime(), TakePart(t.Section), HandName(t.Hands), mode,
            t.Accuracy, Durations.Clock(TimeSpan.FromMilliseconds(t.LengthMs)));
    }

    /// <summary>"Whole piece · both hands · 90 % (♩ = 108)", or without the tempo before it is known.</summary>
    public string PerformSetup(int percent, double? bpm) => bpm is { } b ? Format("PfSetup", percent, b) : Format("PfSetupNoBpm", percent);

    [GeneratedRegex(@"^([A-G](?:#|b|♯|♭)?) (major|minor)$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>"F♯ major" (a piece's or scale's key as the library writes it) in the language; anything else as it is.</summary>
    public string KeyName(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var m = KeyPattern().Match(key);
        return m.Success ? Format(m.Groups[2].Value == "major" ? "KyMajor" : "KyMinor", m.Groups[1].Value) : key;
    }

    /// <summary>"D major scale", "F♯ minor scale (harmonic) · 2 octaves".</summary>
    public string ScaleTitle(ScaleKey key, int octaves)
    {
        ArgumentNullException.ThrowIfNull(key);
        var title = Format(key.Mode == ScaleMode.Major ? "ScTitleMajor" : "ScTitleMinor", KeyName(key.Name));
        return octaves == 2 ? title + Get("ScTwoOctavesSuffix") : title;
    }

    /// <summary>"D major · reached 68 %": the scale practised last, or null when none was.</summary>
    public string? ScalesLastLine(IEnumerable<HistoryEntry> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        var e = history.Where(h => Scales.IsScale(h.ScoreId)).MaxBy(h => h.FinishedAt);
        if (e is null || Scales.ParseId(e.ScoreId) is not var (key, octaves))
        {
            return null;
        }

        var result = e.Ladder is { } l
            ? l.Reached is { } r ? Format("ScReached", r) : Get("ScNotReached")
            : e.TempoPercent is { } t ? Format("ScPercent", t) : Get("ScWaitMode");
        return string.Join(" · ", new[] { KeyName(key.Name), octaves == 2 ? Get("ScTwoOctaves") : null, result }.OfType<string>());
    }

    /// <summary>What a score file says, above the import form: "4/4 · C major · 16 measures · 1:04 at 60 BPM".</summary>
    public string ImportFacts(string metre, string key, int measures, int durationSeconds, double tempo)
    {
        var parts = new List<string> { metre };
        if (key.Length > 0)
        {
            parts.Add(KeyName(key));
        }

        if (measures > 0)
        {
            parts.Add(Format("OmMeasures", measures));
            parts.Add(Format("OmDuration", durationSeconds / 60, durationSeconds % 60, tempo));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>"Movement 2" or "The score": what an OMR problem is about.</summary>
    public string OmrPart(int movement) => movement > 0 ? Format("OmMovement", movement) : Get("OmTheScore");

    /// <summary>The computer keyboard's map in words: "Keys: A W S … K = C4–C5 · Z/X octave down/up".</summary>
    public string KeyMap(int baseNote) =>
        Format("KmKeys", string.Join(' ', ComputerKeyboard.NoteKeys.Select(k => k.Key)), baseNote / 12 - 1, baseNote / 12, ComputerKeyboard.OctaveDown, ComputerKeyboard.OctaveUp);
}
