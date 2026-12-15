using System.Globalization;

namespace PianoCoach.Practice;

/// <summary>An interval or a triad to hear (docs/ux.md "Intervals and chords"): semitones above the lowest note and staff steps for spelling.</summary>
public sealed record EarItem(string Key, string Label, IReadOnlyList<int> Semitones, IReadOnlyList<int> Steps)
{
    public static readonly EarItem Minor2nd = new("m2", "Minor 2nd", [0, 1], [0, 1]);
    public static readonly EarItem Major2nd = new("M2", "Major 2nd", [0, 2], [0, 1]);
    public static readonly EarItem Minor3rd = new("m3", "Minor 3rd", [0, 3], [0, 2]);
    public static readonly EarItem Major3rd = new("M3", "Major 3rd", [0, 4], [0, 2]);
    public static readonly EarItem Perfect4th = new("P4", "Perfect 4th", [0, 5], [0, 3]);
    public static readonly EarItem Tritone = new("TT", "Tritone", [0, 6], [0, 3]);
    public static readonly EarItem Perfect5th = new("P5", "Perfect 5th", [0, 7], [0, 4]);
    public static readonly EarItem Minor6th = new("m6", "Minor 6th", [0, 8], [0, 5]);
    public static readonly EarItem Major6th = new("M6", "Major 6th", [0, 9], [0, 5]);
    public static readonly EarItem Minor7th = new("m7", "Minor 7th", [0, 10], [0, 6]);
    public static readonly EarItem Major7th = new("M7", "Major 7th", [0, 11], [0, 6]);
    public static readonly EarItem Octave = new("P8", "Octave", [0, 12], [0, 7]);
    public static readonly EarItem MajorTriad = new("maj", "Major triad", [0, 4, 7], [0, 2, 4]);
    public static readonly EarItem MinorTriad = new("min", "Minor triad", [0, 3, 7], [0, 2, 4]);

    public static readonly IReadOnlyList<EarItem> All =
        [Minor2nd, Major2nd, Minor3rd, Major3rd, Perfect4th, Tritone, Perfect5th, Minor6th, Major6th, Minor7th, Major7th, Octave, MajorTriad, MinorTriad];

    public bool IsTriad => Semitones.Count == 3;

    /// <summary>The lowest note's lowest MIDI key: C3.</summary>
    public const int LowestLow = 48;

    /// <summary>The lowest note's highest MIDI key: C5 for an interval, G4 for a triad.</summary>
    public int HighestLow => IsTriad ? 67 : 72;

    public static EarItem? OfKey(string key) => All.FirstOrDefault(i => i.Key == key);

    public bool Equals(EarItem? other) => other is not null && Key == other.Key;

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
}

/// <summary>How the notes sound: one after another up or down, or all together.</summary>
public enum EarDirection { Up, Down, Together }

/// <summary>What is asked, without where: an <paramref name="Item"/> heard in a <paramref name="Direction"/>. Accuracy is kept per kind.</summary>
public sealed record EarKind(EarItem Item, EarDirection Direction)
{
    /// <summary>"m6:down": how the kind is saved.</summary>
    public string Key => $"{Item.Key}:{DirectionKey(Direction)}";

    /// <summary>"Minor 6th, down": the kind's name, shown only after the set.</summary>
    public string Label => $"{Item.Label}, {DirectionKey(Direction)}";

    private static string DirectionKey(EarDirection d) => d switch
    {
        EarDirection.Up => "up",
        EarDirection.Down => "down",
        _ => "together",
    };

    public static EarKind? OfKey(string key)
    {
        var parts = (key ?? "").Split(':');
        if (parts.Length != 2 || EarItem.OfKey(parts[0]) is not { } item)
        {
            return null;
        }

        EarDirection? d = parts[1] switch { "up" => EarDirection.Up, "down" => EarDirection.Down, "together" => EarDirection.Together, _ => null };
        return d is { } dir ? new EarKind(item, dir) : null;
    }

    /// <summary>"Minor 6th, down" for a saved key, or the key itself when it is unknown.</summary>
    public static string LabelOf(string key) => OfKey(key)?.Label ?? key;
}

/// <summary>One prompt: a <paramref name="Kind"/> whose lowest note is <paramref name="Low"/> (MIDI).</summary>
public sealed record IntervalPrompt(EarKind Kind, int Low)
{
    private static readonly string[] SharpNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
    private static readonly string[] FlatNames = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];

    /// <summary>Low to high, spelt from the lowest note's letter with at most one sharp or flat each.</summary>
    public IReadOnlyList<DrillNote> Notes { get; } = Spell(Low, Kind.Item);

    public bool Together => Kind.Direction == EarDirection.Together;

    /// <summary>The keys in the order they sound and are answered; together: low to high, in any order.</summary>
    public IReadOnlyList<int> Pitches =>
        Kind.Direction == EarDirection.Down ? [.. Kind.Item.Semitones.Select(s => Low + s).Reverse()] : [.. Kind.Item.Semitones.Select(s => Low + s)];

    /// <summary>The note named on screen: the first to sound, or the lowest when together.</summary>
    public DrillNote Given => Kind.Direction == EarDirection.Down ? Notes[^1] : Notes[0];

    /// <summary>"Starts on E4" or "Lowest note C4", with ♯ and ♭.</summary>
    public string GivenLine => (Together ? "Lowest note " : "Starts on ") + DrillPrompt.Show(Given.Name);

    /// <summary>Which prompt it is: never the same twice in a row.</summary>
    public string Id => string.Create(CultureInfo.InvariantCulture, $"{Kind.Key}:{Low}");

    /// <summary>Treble unless the notes lie mostly below middle C.</summary>
    public Clef Clef => Notes.Sum(n => n.Midi) >= 60 * Notes.Count ? Clef.Treble : Clef.Bass;

    public static IReadOnlyList<DrillNote> Spell(int low, EarItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var octave = (int)Math.Floor(low / 12.0) - 1;
        var pc = ((low % 12) + 12) % 12;
        var roots = new[] { SharpNames[pc], FlatNames[pc] }.Distinct().Select(n => DrillNote.Parse(n + octave.ToString(CultureInfo.InvariantCulture))!);
        IReadOnlyList<DrillNote>? best = null;
        foreach (var root in roots)
        {
            var notes = new List<DrillNote>();
            for (var i = 0; i < item.Semitones.Count; i++)
            {
                var natural = DrillNote.Natural(root.Diatonic + item.Steps[i]);
                var alter = low + item.Semitones[i] - natural.Midi;
                if (alter is < -1 or > 1)
                {
                    notes = null;
                    break;
                }

                notes.Add(natural with { Alter = alter });
            }

            if (notes is not null && (best is null || notes.Count(n => n.Alter != 0) < best.Count(n => n.Alter != 0)))
            {
                best = notes;
            }
        }

        return best ?? [.. item.Semitones.Select(s => DrillNote.Parse(DrillNote.NameOf(low + s))!)];
    }
}

/// <summary>The five Intervals and chords levels; each adds kinds to the levels before it (docs/ux.md "Intervals and chords").</summary>
public static class IntervalLevels
{
    public const int Max = 5;

    public static readonly IReadOnlyList<string> Names = ["Up", "Up and down", "All intervals", "Together", "Triads"];

    public static string Name(int level) => Names[Math.Clamp(level, 1, Max) - 1];

    private static readonly EarItem[] Intervals = [.. EarItem.All.Where(i => !i.IsTriad)];
    private static readonly EarItem[] First = [EarItem.Major2nd, EarItem.Major3rd, EarItem.Perfect5th, EarItem.Octave];
    private static readonly EarItem[] Second = [EarItem.Minor3rd, EarItem.Perfect4th, EarItem.Major6th];
    private static readonly EarItem[] Third = [.. Intervals.Except(First).Except(Second)];

    private static EarKind[] Of(IEnumerable<EarItem> items, params EarDirection[] directions) =>
        [.. items.SelectMany(i => directions.Select(d => new EarKind(i, d)))];

    private static readonly EarKind[][] Added =
    [
        Of(First, EarDirection.Up),
        [.. Of(Second, EarDirection.Up), .. Of(First.Concat(Second), EarDirection.Down)],
        Of(Third, EarDirection.Up, EarDirection.Down),
        Of(Intervals, EarDirection.Together),
        Of([EarItem.MajorTriad, EarItem.MinorTriad], EarDirection.Up, EarDirection.Down, EarDirection.Together),
    ];

    /// <summary>The kinds <paramref name="level"/> adds.</summary>
    public static IReadOnlyList<EarKind> NewAt(int level) => Added[Math.Clamp(level, 1, Max) - 1];

    /// <summary>Every kind up to and including <paramref name="level"/>.</summary>
    public static IReadOnlyList<EarKind> UpTo(int level) => [.. Added.Take(Math.Clamp(level, 1, Max)).SelectMany(k => k)];

    /// <summary>A random prompt of <paramref name="level"/>: half of them, on average, of its new kinds; the lowest note any key in range.</summary>
    public static IntervalPrompt Prompt(int level, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var kinds = random.Next(2) == 0 ? NewAt(level) : UpTo(level);
        var kind = kinds[random.Next(kinds.Count)];
        return new IntervalPrompt(kind, random.Next(EarItem.LowestLow, kind.Item.HighestLow + 1));
    }
}

/// <summary>What a played key did to the prompt being answered.</summary>
public abstract record IntervalAnswer
{
    /// <summary>Not answering now: the sound is playing or has not been heard, or no prompt is open.</summary>
    public sealed record Ignored : IntervalAnswer;

    /// <summary>Right so far: <paramref name="Count"/> of the prompt's notes are played in order, or held down when together.</summary>
    public sealed record Progress(int Count) : IntervalAnswer;

    /// <summary>Not one of the notes, or not the next: a miss, and the answer starts again.</summary>
    public sealed record Wrong(int Played) : IntervalAnswer;

    /// <summary>Answered; <paramref name="LevelChange"/> is +1, −1 or 0.</summary>
    public sealed record Right(IntervalPrompt Prompt, long ResponseMs, bool FirstTry, int LevelChange) : IntervalAnswer;
}

/// <summary>
/// A finished Intervals and chords set as saved per profile (docs/ux.md "Intervals and chords"). <paramref name="Heard"/>
/// and <paramref name="Right"/> (at the first try) count per <see cref="EarKind.Key"/>.
/// </summary>
public sealed record IntervalRecord(string Id, DateTimeOffset FinishedAt, int Answered, int RightFirstTry, int Replays, long? MedianMs, int StartLevel, int EndLevel,
    IReadOnlyDictionary<string, int> Heard, IReadOnlyDictionary<string, int> Right)
{
    /// <summary>Up to <paramref name="count"/> kinds missed most in this set, most first, then by name: ("Minor 6th, down", 2).</summary>
    public IReadOnlyList<KeyValuePair<string, int>> MostMissed(int count = 3) =>
        [.. Heard.Select(h => new KeyValuePair<string, int>(EarKind.LabelOf(h.Key), h.Value - Right.GetValueOrDefault(h.Key)))
            .Where(m => m.Value > 0)
            .OrderByDescending(m => m.Value).ThenBy(m => m.Key, StringComparer.Ordinal)
            .Take(count)];
}

/// <summary>
/// One Intervals and chords set (docs/ux.md "Intervals and chords"): ten prompts answered by playing them, adapting the
/// level as Play it back does. Deterministic for a given <see cref="Random"/>; times are the caller's clock in ms. The
/// caller plays each prompt and calls <see cref="Listened"/> once it has finished sounding; keys before then are ignored.
/// The caller reports every key going down (<see cref="Played"/>) and up (<see cref="Released"/>), also while the sound
/// plays, so a key still down from before never counts toward an answer played together.
/// </summary>
public sealed class IntervalDrill
{
    public const int Prompts = 10;
    public const int StreakUp = 3;
    public const int Recent = 4;
    public const int MissesDown = 2;

    /// <summary>A missed prompt comes back within this many prompts after it.</summary>
    public const int ComeBackWithin = 3;

    /// <summary>Quarter notes at 90 bpm; together sounds for <see cref="TogetherBeats"/> beats.</summary>
    public const double BeatMs = 60_000.0 / 90;

    public const int TogetherBeats = 2;

    private readonly Random _random;
    private readonly int _prompts;
    private int _shown;
    private string? _previous;
    private bool _missedThis;
    private bool _freeReplay;
    private long _listenedAtMs;
    private int _played;
    private readonly HashSet<int> _held = [];
    private readonly HashSet<int> _down = [];
    private readonly List<long> _times = [];
    private readonly List<bool> _outcomes = [];
    private readonly Dictionary<string, int> _heard = [];
    private readonly Dictionary<string, int> _right = [];

    // Missed prompts still to come back, by id, with the first and the last prompt number they may be shown as.
    private readonly Dictionary<string, (IntervalPrompt Prompt, int From, int Due)> _owed = [];

    public IntervalDrill(int startLevel = 1, Random? random = null, int prompts = Prompts)
    {
        StartLevel = Math.Clamp(startLevel, 1, IntervalLevels.Max);
        Level = StartLevel;
        _random = random ?? new Random();
        _prompts = prompts;
    }

    public int StartLevel { get; }

    public int Level { get; private set; }

    /// <summary>The prompt open now; null before the first, between answers and after the set.</summary>
    public IntervalPrompt? Prompt { get; private set; }

    /// <summary>The open prompt has been heard to its end and can be answered.</summary>
    public bool Answering { get; private set; }

    /// <summary>The notes of the open prompt are shown (Show notes).</summary>
    public bool NotesShown { get; private set; }

    /// <summary>Notes right so far: played in order, or held down now when together.</summary>
    public int Count => Prompt?.Together == true ? _held.Count : _played;

    /// <summary>How many prompts have been given (the first is 1).</summary>
    public int Shown => _shown;

    public int Answered { get; private set; }

    public int RightFirstTry { get; private set; }

    public int Replays { get; private set; }

    /// <summary>Prompts in a row right at the first try since the level last changed.</summary>
    public int Streak => _outcomes.AsEnumerable().Reverse().TakeWhile(o => o).Count();

    public bool IsOver => Answered >= _prompts;

    /// <summary>The next prompt to play; null once the set has all its prompts.</summary>
    public IntervalPrompt? Next()
    {
        if (IsOver)
        {
            Prompt = null;
            return null;
        }

        _shown++;
        var due = _owed.Values.Where(o => o.From <= _shown && o.Prompt.Id != _previous).OrderBy(o => o.Due).Select(o => o.Prompt).FirstOrDefault();
        var p = due ?? Choose();
        _owed.Remove(p.Id);
        Prompt = p;
        _previous = p.Id;
        Answering = false;
        NotesShown = false;
        _missedThis = false;
        _freeReplay = false;
        Restart();
        return p;
    }

    private IntervalPrompt Choose()
    {
        for (var i = 0; i < 100; i++)
        {
            var p = IntervalLevels.Prompt(Level, _random);
            if (p.Id != _previous)
            {
                return p;
            }
        }

        throw new InvalidOperationException($"No new prompt at level {Level}.");
    }

    private void Restart()
    {
        _played = 0;
        _held.Clear();
    }

    /// <summary>The prompt has finished sounding at <paramref name="nowMs"/>: the answer starts, and its time counts from now.</summary>
    public void Listened(long nowMs)
    {
        if (Prompt is null)
        {
            return;
        }

        Answering = true;
        _listenedAtMs = nowMs;
    }

    /// <summary>
    /// The sound stopped before its end (the app went to the background): it is not answering until it is heard again,
    /// and the Replay that plays it again is not counted.
    /// </summary>
    public void Interrupted()
    {
        if (Prompt is null || Answering)
        {
            return;
        }

        _freeReplay = true;
        Restart();
    }

    /// <summary>Replay: it sounds again and the answer starts again; not a miss.</summary>
    public void Replay()
    {
        if (Prompt is null)
        {
            return;
        }

        if (_freeReplay)
        {
            _freeReplay = false;
        }
        else
        {
            Replays++;
        }

        Answering = false;
        Restart();
    }

    /// <summary>Show notes: the notes are shown until answered, and count as a miss.</summary>
    public void ShowNotes()
    {
        if (Prompt is null)
        {
            return;
        }

        NotesShown = true;
        _missedThis = true;
    }

    /// <summary>A key went down at <paramref name="nowMs"/>.</summary>
    public IntervalAnswer Played(int pitch, long nowMs)
    {
        _down.Add(pitch);
        if (Prompt is not { } p || !Answering)
        {
            return new IntervalAnswer.Ignored();
        }

        var pitches = p.Pitches;
        if (p.Together)
        {
            if (!pitches.Contains(pitch))
            {
                // The keys still down do not count again: the player lifts and plays it again.
                _missedThis = true;
                _held.Clear();
                return new IntervalAnswer.Wrong(pitch);
            }

            _held.Add(pitch);

            // A key that is not one of the notes still down (pressed wrong, or while the sound played): no answer until it is lifted.
            if (_down.Any(k => !pitches.Contains(k)))
            {
                return new IntervalAnswer.Progress(_held.Count);
            }

            return _held.Count < pitches.Count ? new IntervalAnswer.Progress(_held.Count) : Answer(p, nowMs);
        }

        if (pitch != pitches[_played])
        {
            _missedThis = true;
            _played = 0;
            return new IntervalAnswer.Wrong(pitch);
        }

        _played++;
        return _played < pitches.Count ? new IntervalAnswer.Progress(_played) : Answer(p, nowMs);
    }

    /// <summary>A key came up: it no longer counts toward, or blocks, a prompt played together.</summary>
    public void Released(int pitch)
    {
        _down.Remove(pitch);
        _held.Remove(pitch);
    }

    private IntervalAnswer.Right Answer(IntervalPrompt p, long nowMs)
    {
        Prompt = null;
        Answering = false;
        Restart();
        Answered++;
        var ms = Math.Max(0, nowMs - _listenedAtMs);
        _times.Add(ms);
        var first = !_missedThis;
        var key = p.Kind.Key;
        _heard[key] = _heard.GetValueOrDefault(key) + 1;
        if (first)
        {
            RightFirstTry++;
            _right[key] = _right.GetValueOrDefault(key) + 1;
        }
        else
        {
            // Not the very next prompt (never the one before), and at the latest the third after it.
            _owed[p.Id] = (p, _shown + 2 + _random.Next(ComeBackWithin - 1), _shown + ComeBackWithin);
        }

        _outcomes.Add(first);
        var change = Streak >= StreakUp && Level < IntervalLevels.Max ? 1
            : _outcomes.TakeLast(Recent).Count(o => !o) >= MissesDown && Level > 1 ? -1
            : 0;
        if (change != 0)
        {
            Level += change;
            _outcomes.Clear();
        }

        return new IntervalAnswer.Right(p, ms, first, change);
    }

    /// <summary>The set as saved; a prompt still open does not count.</summary>
    public IntervalRecord Record(DateTimeOffset finishedAt, string? id = null) =>
        new(id ?? Guid.NewGuid().ToString("N"), finishedAt, Answered, RightFirstTry, Replays, NoteDrill.Median(_times), StartLevel, Level,
            new Dictionary<string, int>(_heard), new Dictionary<string, int>(_right));
}

/// <summary>A profile's accuracy for one kind over all its sets.</summary>
public sealed record KindAccuracy(string Key, int Heard, int Right)
{
    public string Label => EarKind.LabelOf(Key);

    public int Percent => (int)Math.Round(100.0 * Right / Heard, MidpointRounding.AwayFromZero);
}

public static class IntervalAccuracy
{
    /// <summary>Kinds heard at least this often are listed.</summary>
    public const int MinHeard = 3;

    /// <summary>Per kind over <paramref name="sets"/>, those heard at least <see cref="MinHeard"/> times, lowest accuracy first, then by name.</summary>
    public static IReadOnlyList<KindAccuracy> Of(IEnumerable<IntervalRecord> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        var heard = new Dictionary<string, int>();
        var right = new Dictionary<string, int>();
        foreach (var s in sets)
        {
            foreach (var (k, n) in s.Heard)
            {
                heard[k] = heard.GetValueOrDefault(k) + n;
            }

            foreach (var (k, n) in s.Right)
            {
                right[k] = right.GetValueOrDefault(k) + n;
            }
        }

        return [.. heard.Where(h => h.Value >= MinHeard)
            .Select(h => new KindAccuracy(h.Key, h.Value, Math.Min(right.GetValueOrDefault(h.Key), h.Value)))
            .OrderBy(a => (double)a.Right / a.Heard).ThenBy(a => a.Label, StringComparer.Ordinal)];
    }
}
