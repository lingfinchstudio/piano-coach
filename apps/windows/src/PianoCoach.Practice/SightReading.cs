using System.Globalization;
using System.Text;

namespace PianoCoach.Practice;

/// <summary>
/// The key of a sight-reading excerpt: its tonic's letter <see cref="Step"/> (one of <c>CDEFGAB</c>) and
/// <see cref="Alter"/>, its key signature in <see cref="Fifths"/> and its scale as semitones above the tonic for degrees 1–7.
/// </summary>
public sealed record SightKey(char Step, int Alter, int Fifths, bool Minor, IReadOnlyList<int> Intervals)
{
    /// <summary>"B♭ major", "E minor".</summary>
    public string Name => $"{Step}{Alter switch { -1 => "♭", 1 => "♯", _ => "" }} {(Minor ? "minor" : "major")}";

    public bool Equals(SightKey? other) => other is not null && other.Name == Name && other.Intervals.SequenceEqual(Intervals);

    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);
}

/// <summary>One note of an excerpt: its spelling and length in eighths.</summary>
public sealed record SightNote(char Step, int Alter, int Octave, int Eighths)
{
    public int Midi => ((Octave + 1) * 12) + Scales.Natural(Step) + Alter;
}

/// <summary>A generated excerpt (docs/ux.md "Sight-reading"); a hand not played has no notes.</summary>
public sealed record SightExcerpt(int Level, SightKey Key, int Beats, int TempoBpm, int Measures, IReadOnlyList<SightNote> Right, IReadOnlyList<SightNote> Left)
{
    /// <summary>The excerpt's identity: key, meter and each hand's pitches and durations in order.</summary>
    public string Identity => $"{Key.Name}|{Beats}/4|R:{Hand(Right)}|L:{Hand(Left)}";

    /// <summary>The eighths of one measure.</summary>
    public int MeasureEighths => Beats * 2;

    private static string Hand(IEnumerable<SightNote> notes) =>
        string.Join(",", notes.Select(n => string.Create(CultureInfo.InvariantCulture, $"{n.Midi}/{n.Eighths}")));
}

/// <summary>
/// Generated sight-reading excerpts (backlog P12 part 1, docs/ux.md "Sight-reading"): six levels of rules, each excerpt
/// drawn with a <see cref="Random"/> and written as a MusicXML score. The same rules as Android's <c>SightReading</c>. Pure.
/// </summary>
public static class SightReading
{
    public const int MaxLevel = 6;

    private static readonly int[] Major = [0, 2, 4, 5, 7, 9, 11];
    private static readonly int[] NaturalMinor = [0, 2, 3, 5, 7, 8, 10];
    private static readonly int[] HarmonicMinor = [0, 2, 3, 5, 7, 8, 11];
    private static readonly int[] Tempi = [60, 60, 66, 66, 72, 80];
    private const string StepLetters = "CDEFGAB";

    public static SightKey C { get; } = new('C', 0, 0, false, Major);

    public static SightKey G { get; } = new('G', 0, 1, false, Major);

    public static SightKey F { get; } = new('F', 0, -1, false, Major);

    public static SightKey D { get; } = new('D', 0, 2, false, Major);

    public static SightKey BFlat { get; } = new('B', -1, -2, false, Major);

    public static SightKey AMinor { get; } = new('A', 0, 0, true, NaturalMinor);

    public static SightKey A { get; } = new('A', 0, 3, false, Major);

    public static SightKey EFlat { get; } = new('E', -1, -3, false, Major);

    public static SightKey EMinor { get; } = new('E', 0, 1, true, HarmonicMinor);

    public static SightKey DMinor { get; } = new('D', 0, -1, true, HarmonicMinor);

    /// <summary>The keys of <paramref name="level"/>.</summary>
    public static IReadOnlyList<SightKey> Keys(int level) => level switch
    {
        1 or 2 => [C],
        3 or 4 => [C, G, F],
        5 => [C, G, F, D, BFlat, AMinor],
        _ => [C, G, F, D, BFlat, AMinor, A, EFlat, EMinor, DMinor],
    };

    public static int Tempo(int level) => Tempi[level - 1];

    public static int Measures(int level) => level == MaxLevel ? 8 : 4;

    /// <summary>The largest move between two notes of the melody, in scale degrees: steps, then thirds, then up to a fifth.</summary>
    public static int MaxMove(int level) => level switch
    {
        1 or 2 => 1,
        3 or 4 => 2,
        _ => 4,
    };

    /// <summary>Melody rhythms of one measure of <paramref name="beats"/> quarters at <paramref name="level"/>, in eighths.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> MelodyRhythms(int level, int beats)
    {
        IReadOnlyList<IReadOnlyList<int>> plain = beats == 4
            ? [[8], [4, 4], [4, 2, 2], [2, 2, 4], [2, 2, 2, 2]]
            : [[4, 2], [2, 4], [2, 2, 2]];
        IReadOnlyList<IReadOnlyList<int>> dotted = beats == 4 ? [[6, 2]] : [[6]];
        IReadOnlyList<IReadOnlyList<int>> eighths = beats == 4
            ? [[1, 1, 2, 2, 2], [2, 1, 1, 4], [3, 1, 2, 2], [2, 2, 3, 1], [3, 1, 4]]
            : [[1, 1, 2, 2], [3, 1, 2], [2, 1, 1, 2]];
        return level switch
        {
            <= 2 => plain,
            <= 4 => [.. plain, .. dotted],
            _ => [.. plain, .. dotted, .. eighths],
        };
    }

    /// <summary>Left-hand rhythms of one measure under a melody, from level 4.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> BassRhythms(int level, int beats)
    {
        IReadOnlyList<IReadOnlyList<int>> held = beats == 4 ? [[8], [4, 4]] : [[6]];
        IReadOnlyList<IReadOnlyList<int>> quarters = beats == 4 ? [[4, 2, 2], [2, 2, 4], [2, 2, 2, 2]] : [[4, 2], [2, 2, 2]];
        return level == MaxLevel ? [.. held, .. quarters] : held;
    }

    /// <summary>The five-finger position's lowest degree in <paramref name="measure"/> (0-based): the tonic's, except at level 6 where measures 5–6 are on the dominant's.</summary>
    public static int PositionBase(int level, int measure) => level == MaxLevel && measure is 4 or 5 ? 4 : 0;

    /// <summary>A new excerpt at <paramref name="level"/>.</summary>
    public static SightExcerpt Excerpt(int level, Random random)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, MaxLevel);
        ArgumentNullException.ThrowIfNull(random);
        var keys = Keys(level);
        var key = keys[random.Next(keys.Count)];
        var beats = level >= 3 && random.Next(2) == 1 ? 3 : 4;
        var measures = Measures(level);
        ScaleHand? hand = level switch
        {
            1 => ScaleHand.Right,
            2 => ScaleHand.Left,
            3 => random.Next(2) == 1 ? ScaleHand.Right : ScaleHand.Left,
            _ => null,
        };
        var melodyOctave = hand == ScaleHand.Left ? 3 : 4;
        IReadOnlyList<SightNote>? melody = null;
        while (melody is null)
        {
            melody = Melody(level, key, beats, measures, melodyOctave, random);
        }

        IReadOnlyList<SightNote> bass = hand is null ? Bass(level, key, beats, measures, random) : [];
        return new SightExcerpt(level, key, beats, Tempo(level), measures, hand == ScaleHand.Left ? [] : melody, hand == ScaleHand.Left ? melody : bass);
    }

    /// <summary>A melody starting and ending on the tonic, or null when the walk drawn cannot end there.</summary>
    private static List<SightNote>? Melody(int level, SightKey key, int beats, int measures, int octave, Random random)
    {
        var rhythms = MelodyRhythms(level, beats);
        var move = MaxMove(level);
        var notes = new List<SightNote>();
        var degree = 0;
        for (var m = 0; m < measures; m++)
        {
            var last = m == measures - 1;
            IReadOnlyList<int> rhythm = last ? [beats * 2] : rhythms[random.Next(rhythms.Count)];
            var bottom = PositionBase(level, m);
            for (var i = 0; i < rhythm.Count; i++)
            {
                if (m > 0 || i > 0)
                {
                    if (last)
                    {
                        degree = 0;
                    }
                    else
                    {
                        var penultimate = m == measures - 2 && i == rhythm.Count - 1;
                        var from = degree;
                        var options = Enumerable.Range(bottom, 5)
                            .Where(d => d != from && Math.Abs(d - from) <= move && (!penultimate || d is >= 1 && d <= move))
                            .ToList();
                        if (options.Count == 0)
                        {
                            return null; // a walk that cannot reach the tonic in time is drawn again
                        }

                        degree = options[random.Next(options.Count)];
                    }
                }

                notes.Add(Note(key, degree, octave, rhythm[i]));
            }
        }

        return notes;
    }

    private static List<SightNote> Bass(int level, SightKey key, int beats, int measures, Random random)
    {
        var rhythms = BassRhythms(level, beats);
        var notes = new List<SightNote>();
        for (var m = 0; m < measures; m++)
        {
            if (m == measures - 1)
            {
                notes.Add(Note(key, 0, 3, beats * 2));
                continue;
            }

            foreach (var eighths in rhythms[random.Next(rhythms.Count)])
            {
                notes.Add(Note(key, random.Next(2) == 1 ? 0 : -3, 3, eighths));
            }
        }

        return notes;
    }

    /// <summary>Scale degree <paramref name="degree"/> (0 the tonic, negative below it) with the tonic in <paramref name="octave"/>.</summary>
    public static SightNote Note(SightKey key, int degree, int octave, int eighths)
    {
        ArgumentNullException.ThrowIfNull(key);
        var stepIndex = StepLetters.IndexOf(key.Step, StringComparison.Ordinal) + degree;
        var step = StepLetters[FloorMod(stepIndex, 7)];
        var target = Scales.Natural(key.Step) + key.Alter + key.Intervals[FloorMod(degree, 7)];
        var alter = FloorMod(target - Scales.Natural(step) + 6, 12) - 6;
        return new SightNote(step, alter, octave + (int)Math.Floor(stepIndex / 7.0), eighths);
    }

    private static int FloorMod(int x, int m) => ((x % m) + m) % m;

    /// <summary>"Sight-reading · Level 2".</summary>
    public static string Title(int level) => string.Create(CultureInfo.InvariantCulture, $"Sight-reading · Level {level}");

    /// <summary>
    /// The notes of <paramref name="notes"/> that fall in measure <paramref name="index"/> (0-based), with their start in
    /// eighths within the measure.
    /// </summary>
    public static IReadOnlyList<(int Start, SightNote Note)> InMeasure(IReadOnlyList<SightNote> notes, int index, int measureEighths)
    {
        ArgumentNullException.ThrowIfNull(notes);
        var at = 0;
        var result = new List<(int, SightNote)>();
        foreach (var n in notes)
        {
            if (at / measureEighths == index)
            {
                result.Add((at % measureEighths, n));
            }

            at += n.Eighths;
        }

        return result;
    }

    /// <summary>
    /// The excerpt's onsets as tempo-mode events (R6): both hands merged in time, a chord where they start together. The
    /// same events the engraved score gives, for planning a run without engraving it (the test-mode fake piano).
    /// </summary>
    public static IReadOnlyList<PracticeEvent> Events(SightExcerpt excerpt)
    {
        ArgumentNullException.ThrowIfNull(excerpt);
        var onsets = new SortedDictionary<int, SortedSet<int>>();
        foreach (var hand in new[] { excerpt.Right, excerpt.Left })
        {
            var at = 0;
            foreach (var n in hand)
            {
                if (!onsets.TryGetValue(at, out var pitches))
                {
                    pitches = [];
                    onsets[at] = pitches;
                }

                pitches.Add(n.Midi);
                at += n.Eighths;
            }
        }

        var measure = excerpt.MeasureEighths;
        return [.. onsets.Select(o => new PracticeEvent((o.Key / measure) + 1, ((o.Key % measure) / 2.0) + 1, [.. o.Value], o.Key / 2.0))];
    }

    /// <summary>
    /// The score: one piano part, the key signature, the meter, quarter = the level's tempo, a treble staff for the right
    /// hand alone, a bass staff for the left hand alone, a grand staff for both; accidentals where the key signature or an
    /// earlier note of the same step and octave in the measure does not give the pitch.
    /// </summary>
    public static string MusicXml(SightExcerpt e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var both = e.Right.Count > 0 && e.Left.Count > 0;
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8"?>""");
        sb.Append("""<score-partwise version="4.0">""");
        sb.Append("<work><work-title>").Append(Title(e.Level)).Append("</work-title></work>");
        sb.Append("""<part-list><score-part id="P1"><part-name>Piano</part-name></score-part></part-list>""");
        sb.Append("""<part id="P1">""");
        for (var m = 0; m < e.Measures; m++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<measure number="{m + 1}">""");
            if (m == 0)
            {
                sb.Append("<attributes><divisions>2</divisions>");
                sb.Append(CultureInfo.InvariantCulture, $"<key><fifths>{e.Key.Fifths}</fifths>{(e.Key.Minor ? "<mode>minor</mode>" : "")}</key>");
                sb.Append(CultureInfo.InvariantCulture, $"<time><beats>{e.Beats}</beats><beat-type>4</beat-type></time>");
                if (both)
                {
                    sb.Append("<staves>2</staves>");
                    sb.Append("""<clef number="1"><sign>G</sign><line>2</line></clef>""");
                    sb.Append("""<clef number="2"><sign>F</sign><line>4</line></clef></attributes>""");
                }
                else if (e.Right.Count > 0)
                {
                    sb.Append("<clef><sign>G</sign><line>2</line></clef></attributes>");
                }
                else
                {
                    sb.Append("<clef><sign>F</sign><line>4</line></clef></attributes>");
                }

                sb.Append("""<direction placement="above"><direction-type><metronome><beat-unit>quarter</beat-unit>""");
                sb.Append(CultureInfo.InvariantCulture, $"<per-minute>{e.TempoBpm}</per-minute></metronome></direction-type>");
                sb.Append(CultureInfo.InvariantCulture, $"""<sound tempo="{e.TempoBpm}"/></direction>""");
            }

            if (e.Right.Count > 0)
            {
                AppendMeasure(sb, e, e.Right, m, voice: 1, staff: both ? 1 : null);
            }

            if (both)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<backup><duration>{e.MeasureEighths}</duration></backup>");
            }

            if (e.Left.Count > 0)
            {
                AppendMeasure(sb, e, e.Left, m, voice: both ? 5 : 1, staff: both ? 2 : null);
            }

            if (m == e.Measures - 1)
            {
                sb.Append("""<barline location="right"><bar-style>light-heavy</bar-style></barline>""");
            }

            sb.Append("</measure>");
        }

        sb.Append("</part></score-partwise>");
        return sb.ToString();
    }

    private static void AppendMeasure(StringBuilder sb, SightExcerpt e, IReadOnlyList<SightNote> notes, int index, int voice, int? staff)
    {
        var signature = Scales.SignatureAlters(e.Key.Fifths);
        var shown = new Dictionary<(char, int), int>();
        var here = InMeasure(notes, index, e.MeasureEighths);
        for (var i = 0; i < here.Count; i++)
        {
            var (start, n) = here[i];
            sb.Append(CultureInfo.InvariantCulture, $"<note><pitch><step>{n.Step}</step>");
            if (n.Alter != 0)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<alter>{n.Alter}</alter>");
            }

            sb.Append(CultureInfo.InvariantCulture, $"<octave>{n.Octave}</octave></pitch><duration>{n.Eighths}</duration>");
            sb.Append(CultureInfo.InvariantCulture, $"<voice>{voice}</voice><type>{TypeOf(n.Eighths)}</type>");
            if (n.Eighths is 3 or 6)
            {
                sb.Append("<dot/>");
            }

            var current = shown.TryGetValue((n.Step, n.Octave), out var a) ? a : signature[n.Step];
            if (n.Alter != current)
            {
                sb.Append("<accidental>").Append(AccidentalOf(n.Alter)).Append("</accidental>");
                shown[(n.Step, n.Octave)] = n.Alter;
            }

            if (staff is { } s)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<staff>{s}</staff>");
            }

            if (n.Eighths == 1)
            {
                var pairedNext = start % 2 == 0 && i + 1 < here.Count && here[i + 1].Note.Eighths == 1;
                var pairedPrev = start % 2 == 1 && i > 0 && here[i - 1].Note.Eighths == 1 && here[i - 1].Start == start - 1;
                if (pairedNext)
                {
                    sb.Append("""<beam number="1">begin</beam>""");
                }

                if (pairedPrev)
                {
                    sb.Append("""<beam number="1">end</beam>""");
                }
            }

            sb.Append("</note>");
        }
    }

    private static string TypeOf(int eighths) => eighths switch
    {
        1 => "eighth",
        2 or 3 => "quarter",
        4 or 6 => "half",
        8 => "whole",
        _ => throw new ArgumentOutOfRangeException(nameof(eighths)),
    };

    private static string AccidentalOf(int alter) => alter switch
    {
        -1 => "flat",
        0 => "natural",
        1 => "sharp",
        _ => throw new ArgumentOutOfRangeException(nameof(alter)),
    };
}
