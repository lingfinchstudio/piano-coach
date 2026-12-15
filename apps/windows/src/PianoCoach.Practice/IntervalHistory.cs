using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PianoCoach.Practice;

/// <summary>
/// A profile's finished Intervals and chords sets (docs/ux.md "Intervals and chords"): newest first, at most
/// <see cref="MaxSets"/>, in <c>intervals-{profile}.json</c> apart from the other drills; never uploaded.
/// </summary>
public static class IntervalHistory
{
    public const int MaxSets = 500;
    private const int Version = 1;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private sealed record IntervalDocument(int Version, IReadOnlyList<IntervalRecord> Sets);

    /// <summary><paramref name="sets"/> plus <paramref name="set"/> (replacing one with its id), newest first; only the newest <see cref="MaxSets"/> are kept.</summary>
    public static IReadOnlyList<IntervalRecord> Add(IReadOnlyList<IntervalRecord> sets, IntervalRecord set)
    {
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(set);
        return [.. NewestFirst(sets.Where(s => s.Id != set.Id).Append(set)).Take(MaxSets)];
    }

    public static IEnumerable<IntervalRecord> NewestFirst(IEnumerable<IntervalRecord> sets) =>
        sets.OrderByDescending(s => s.FinishedAt).ThenBy(s => s.Id, StringComparer.Ordinal);

    /// <summary>The level a new set starts at: where the newest set ended, else 1.</summary>
    public static int StartLevel(IReadOnlyList<IntervalRecord> sets) => sets.Count > 0 ? NewestFirst(sets).First().EndLevel : 1;

    /// <summary>A set in one line, as on the Home card: "8/10 · Level 3" (the level it ended on).</summary>
    public static string Brief(IntervalRecord s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return string.Create(CultureInfo.InvariantCulture, $"{s.RightFirstTry}/{s.Answered} · Level {s.EndLevel}");
    }

    public static string Encode(IReadOnlyList<IntervalRecord> sets) => JsonSerializer.Serialize(new IntervalDocument(Version, sets), Json);

    /// <summary>The sets in <paramref name="text"/>; throws <see cref="FormatException"/> if it is not an Intervals and chords file of this version.</summary>
    public static IReadOnlyList<IntervalRecord> Decode(string text)
    {
        IntervalDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize<IntervalDocument>(text, Json);
        }
        catch (JsonException e)
        {
            throw new FormatException("Not an Intervals and chords file.", e);
        }

        if (doc is null || doc.Version != Version || doc.Sets is null || doc.Sets.Any(s => s is null || !IsValid(s)))
        {
            throw new FormatException("Not an Intervals and chords file of a known version.");
        }

        return [.. NewestFirst(doc.Sets).Take(MaxSets)];
    }

    /// <summary>
    /// Every value of the set is one the app can save and show; <see cref="Decode"/> rejects a file with any other. Each
    /// kind is a known one, heard at least once and right at most as often; the counts add up to the set's.
    /// </summary>
    public static bool IsValid(IntervalRecord s) =>
        !string.IsNullOrWhiteSpace(s.Id) && s.FinishedAt.Year is >= 2000 and <= 9000
        && s.Answered >= 0 && s.RightFirstTry >= 0 && s.RightFirstTry <= s.Answered && s.Replays >= 0
        && (s.MedianMs is null ? s.Answered == 0 : s.MedianMs >= 0 && s.Answered > 0)
        && s.StartLevel is >= 1 and <= IntervalLevels.Max && s.EndLevel is >= 1 and <= IntervalLevels.Max
        && s.Heard is not null && s.Right is not null
        && s.Heard.All(h => EarKind.OfKey(h.Key) is not null && h.Value >= 1)
        && s.Right.All(r => s.Heard.TryGetValue(r.Key, out var n) && r.Value >= 1 && r.Value <= n)
        && s.Heard.Values.Sum(n => (long)n) == s.Answered && s.Right.Values.Sum(n => (long)n) == s.RightFirstTry;
}

/// <summary>
/// The MusicXML of an Intervals and chords prompt (docs/ux.md "Intervals and chords", Show notes): one staff with a single
/// clef, no time signature and no bar line, for Verovio to engrave. Up and down: quarter notes in the order they sound;
/// together: one chord. The notes are <see cref="NoteId"/>(0), (1)… in the order they sound (low to high for a chord).
/// </summary>
public static class IntervalScore
{
    public static string NoteId(int index) => "int-n" + index.ToString(CultureInfo.InvariantCulture);

    public static string MusicXml(IntervalPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        var (sign, line) = prompt.Clef == Clef.Treble ? ("G", 2) : ("F", 4);
        IEnumerable<DrillNote> order = prompt.Kind.Direction == EarDirection.Down ? prompt.Notes.Reverse() : prompt.Notes;
        var notes = new StringBuilder();
        var i = 0;
        foreach (var n in order)
        {
            var chord = prompt.Together && i > 0 ? "<chord/>" : "";
            var alter = n.Alter != 0 ? $"<alter>{n.Alter}</alter>" : "";
            var accidental = n.Alter switch { 1 => "<accidental>sharp</accidental>", -1 => "<accidental>flat</accidental>", _ => "" };
            var type = prompt.Together ? "half" : "quarter";
            var duration = prompt.Together ? 2 : 1;
            notes.Append(CultureInfo.InvariantCulture,
                $"<note id=\"{NoteId(i)}\">{chord}<pitch><step>{n.Step}</step>{alter}<octave>{n.Octave}</octave></pitch><duration>{duration}</duration><type>{type}</type>{accidental}</note>");
            i++;
        }

        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <score-partwise version="4.0">
              <part-list><score-part id="P1"><part-name print-object="no">Intervals and chords</part-name></score-part></part-list>
              <part id="P1">
                <measure number="1">
                  <attributes>
                    <divisions>1</divisions>
                    <key><fifths>0</fifths></key>
                    <clef><sign>{sign}</sign><line>{line}</line></clef>
                  </attributes>
                  {notes}
                  <barline location="right"><bar-style>none</bar-style></barline>
                </measure>
              </part>
            </score-partwise>
            """;
    }
}
