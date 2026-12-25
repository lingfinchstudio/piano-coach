using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PianoCoach.Practice;

/// <summary>
/// A finished sight-reading excerpt (docs/ux.md "Sight-reading"): its level and identity, the tempo-mode counts of R9 and
/// the stars. Not a take, and not in best stars, mistakes, practice time or the goal.
/// </summary>
public sealed record SightRecord(
    DateTimeOffset FinishedAt,
    int Level,
    string Identity,
    int TotalEvents,
    int FirstTryEvents,
    int WrongNotes,
    int MissedEvents,
    int Stars,
    int? MeanOffsetMs)
{
    /// <summary>Events right the first time, as a rounded percentage of all events (0 for none).</summary>
    [JsonIgnore]
    public int Percent => TotalEvents == 0 ? 0 : ((200 * FirstTryEvents) + TotalEvents) / (2 * TotalEvents);
}

/// <summary>"Start over" at <paramref name="Level"/>: excerpts saved at that level up to <paramref name="At"/> count as unseen again (they stay in History and adapting).</summary>
public sealed record SightReset(int Level, DateTimeOffset At);

/// <summary>"Change level": from <paramref name="At"/> the profile is at <paramref name="Level"/> with a new run; adapting goes on from there.</summary>
public sealed record SightChoice(int Level, DateTimeOffset At);

/// <summary>Where the adapting stands: the level and how many 3-star and 0–1-star results in a row it has.</summary>
public sealed record SightLevel(int Level, int ThreeStars, int LowStars)
{
    public static SightLevel Start { get; } = new(1, 0, 0);
}

/// <summary>
/// Adapting and unseen excerpts (docs/ux.md "Sight-reading"), the same rules as Android's <c>SightLevels</c>: two 3-star
/// results in a row go up a level, two 0–1-star results in a row go down, and a change starts the run again. Only saved
/// (finished) excerpts count.
/// </summary>
public static class SightLevels
{
    /// <summary>Results in a row that change the level.</summary>
    public const int Run = 2;

    /// <summary>How many of the newest saved excerpts a new one must differ from.</summary>
    public const int Unseen = 50;

    /// <summary>
    /// Where <paramref name="records"/> (any order) leave the adapting; after a level <paramref name="chosen"/> only the
    /// excerpts finished since count, starting a new run at the chosen level.
    /// </summary>
    public static SightLevel Of(IReadOnlyList<SightRecord> records, SightChoice? chosen = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        var state = chosen is null ? SightLevel.Start : new SightLevel(chosen.Level, 0, 0);
        foreach (var r in records.Where(r => chosen is null || r.FinishedAt > chosen.At).OrderBy(r => r.FinishedAt))
        {
            var at = r.Level == state.Level ? state : new SightLevel(r.Level, 0, 0);
            state = After(at, r.Stars);
        }

        return state;
    }

    /// <summary>The adapting after a result of <paramref name="stars"/> at <paramref name="state"/>'s level.</summary>
    public static SightLevel After(SightLevel state, int stars)
    {
        ArgumentNullException.ThrowIfNull(state);
        var three = stars == 3 ? state.ThreeStars + 1 : 0;
        var low = stars <= 1 ? state.LowStars + 1 : 0;
        if (three >= Run && state.Level < SightReading.MaxLevel)
        {
            return new SightLevel(state.Level + 1, 0, 0);
        }

        if (low >= Run && state.Level > 1)
        {
            return new SightLevel(state.Level - 1, 0, 0);
        }

        return new SightLevel(state.Level, three, low);
    }

    /// <summary>
    /// A new excerpt at <paramref name="level"/> whose identity is not among the newest <see cref="Unseen"/> saved ones nor
    /// <paramref name="shown"/> (the one just shown), or null when <paramref name="tries"/> draws found none (exhausted):
    /// a seen excerpt is never given as unseen. Excerpts saved at <paramref name="level"/> up to its
    /// <paramref name="resetAt"/> (Start over) count as unseen again.
    /// </summary>
    public static SightExcerpt? NewExcerpt(
        int level, IReadOnlyList<SightRecord> records, string? shown, Random random, int tries = 1000, DateTimeOffset? resetAt = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        var seen = records.OrderByDescending(r => r.FinishedAt).Take(Unseen)
            .Where(r => resetAt is null || r.Level != level || r.FinishedAt > resetAt)
            .Select(r => r.Identity).ToHashSet(StringComparer.Ordinal);
        if (shown is not null)
        {
            seen.Add(shown);
        }

        for (var n = 0; n < tries; n++)
        {
            var excerpt = SightReading.Excerpt(level, random);
            if (!seen.Contains(excerpt.Identity))
            {
                return excerpt;
            }
        }

        return null;
    }

    /// <summary>A saved excerpt in one line, as in History: "12 May 2025 · Level 2 · ★★ · 90%".</summary>
    public static string Line(SightRecord r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return string.Create(CultureInfo.InvariantCulture,
            $"{r.FinishedAt.ToLocalTime():d MMM yyyy} · Level {r.Level} · {Practice.Stars.Text(r.Stars)} · {r.Percent}%");
    }
}

/// <summary>
/// <c>sight-{profile}.json</c>: the profile's saved excerpts, newest first, at most <see cref="MaxRecords"/>, and (Windows)
/// whether the metronome clicks while playing. A record with a value out of range is dropped; a file of another version
/// or not JSON is unreadable (<see cref="FormatException"/>).
/// </summary>
public static class SightFile
{
    public const int MaxRecords = 500;
    private const int Version = 1;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private sealed record SightDocument(
        int Version, IReadOnlyList<SightRecord?>? Excerpts, bool? Metronome, IReadOnlyList<SightReset?>? Resets = null, SightChoice? Chosen = null);

    public static string Encode(SightData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return JsonSerializer.Serialize(new SightDocument(Version, data.Records, data.Metronome, data.Resets, data.Chosen), Json);
    }

    public static SightData Decode(string text)
    {
        SightDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize<SightDocument>(text, Json);
        }
        catch (JsonException e)
        {
            throw new FormatException("Not a sight-reading file.", e);
        }

        if (doc is null || doc.Version != Version)
        {
            throw new FormatException("Not a sight-reading file of a known version.");
        }

        var records = (doc.Excerpts ?? []).OfType<SightRecord>().Where(IsValid);
        var resets = (doc.Resets ?? []).OfType<SightReset>().Where(r => IsLevel(r.Level))
            .GroupBy(r => r.Level).Select(g => g.MaxBy(r => r.At)!).OrderBy(r => r.Level);
        return new SightData([.. records.OrderByDescending(r => r.FinishedAt).Take(MaxRecords)], doc.Metronome ?? true)
        {
            Resets = [.. resets],
            Chosen = doc.Chosen is { } c && IsLevel(c.Level) ? c : null,
        };
    }

    private static bool IsLevel(int level) => level is >= 1 and <= SightReading.MaxLevel;

    /// <summary>Every value is one the app can save and show.</summary>
    public static bool IsValid(SightRecord r) =>
        r is not null && r.Level is >= 1 and <= SightReading.MaxLevel && !string.IsNullOrEmpty(r.Identity)
        && r.TotalEvents is >= 0 and <= 1000 && r.FirstTryEvents >= 0 && r.FirstTryEvents <= r.TotalEvents
        && r.MissedEvents >= 0 && r.MissedEvents <= r.TotalEvents - r.FirstTryEvents && r.WrongNotes >= 0
        && r.Stars is >= 0 and <= 3;
}

/// <summary>
/// A profile's sight-reading file: its excerpts, newest first, the metronome switch (on by default), the newest Start over
/// of each level and the last level chosen.
/// </summary>
public sealed record SightData(IReadOnlyList<SightRecord> Records, bool Metronome)
{
    public static SightData Empty { get; } = new([], true);

    public IReadOnlyList<SightReset> Resets { get; init; } = [];

    public SightChoice? Chosen { get; init; }

    /// <summary>When <paramref name="level"/> was last started over, if ever.</summary>
    public DateTimeOffset? ResetAt(int level) => Resets.FirstOrDefault(r => r.Level == level)?.At;

    /// <summary>The data with <paramref name="level"/> started over at <paramref name="at"/> (other levels kept).</summary>
    public SightData StartOver(int level, DateTimeOffset at) =>
        this with { Resets = [.. Resets.Where(r => r.Level != level).Append(new SightReset(level, at)).OrderBy(r => r.Level)] };
}

/// <summary>The sight-reading file after a load or save. <paramref name="SetAsideAs"/> names the file an unreadable one was moved to, on the call that moved it.</summary>
public sealed record SightState(SightData Data, string? SetAsideAs);

/// <summary>
/// <c>sight-{profile}.json</c>, kept like the other drills' files (<see cref="DrillStore"/>, whose lock, retire and purge
/// it shares, so deleting the profile deletes it): one load or save at a time, also across windows; each save replaces
/// the file whole; an unreadable file is moved aside, never overwritten; once its profile is deleted no save brings it back.
/// </summary>
public sealed class SightStore(string path) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; } = Path.GetFullPath(path);

    public Task<SightState> LoadAsync() => UpdateAsync(null);

    /// <summary>Adds a finished excerpt; throws <see cref="IOException"/> if the file cannot be read, set aside or saved.</summary>
    public Task<SightState> AddAsync(SightRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!SightFile.IsValid(record))
        {
            throw new ArgumentException("The excerpt has values out of range.", nameof(record));
        }

        return UpdateAsync(d => d with { Records = [.. d.Records.Append(record).OrderByDescending(r => r.FinishedAt).Take(SightFile.MaxRecords)] });
    }

    /// <summary>Start over at <paramref name="level"/>: its excerpts saved so far count as unseen again.</summary>
    public Task<SightState> StartOverAsync(int level, DateTimeOffset at)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, SightReading.MaxLevel);
        return UpdateAsync(d => d.StartOver(level, at));
    }

    /// <summary>Change level: from <paramref name="at"/> the profile is at <paramref name="level"/>, with a new run.</summary>
    public Task<SightState> ChooseLevelAsync(int level, DateTimeOffset at)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, SightReading.MaxLevel);
        return UpdateAsync(d => d with { Chosen = new SightChoice(level, at) });
    }

    /// <summary>Remembers the metronome switch.</summary>
    public Task<SightState> SetMetronomeAsync(bool on) => UpdateAsync(d => d with { Metronome = on });

    private async Task<SightState> UpdateAsync(Func<SightData, SightData>? change)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => LocalFile.Locked(DrillStore.MutexName(FilePath), "Sight-reading is in use by another Piano Coach window. Try again.", () =>
            {
                var data = Read(out var setAside);
                if (change is not null)
                {
                    if (File.Exists(HistoryStore.RetiredPath(FilePath)))
                    {
                        throw new IOException("This profile was deleted, so the excerpt was not saved.");
                    }

                    data = change(data);
                    LocalFile.WriteWhole(FilePath, SightFile.Encode(data));
                }

                return new SightState(data, setAside);
            })).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private SightData Read(out string? setAside)
    {
        setAside = null;
        LocalFile.DeletePartials(FilePath);
        if (!File.Exists(FilePath))
        {
            return SightData.Empty;
        }

        try
        {
            return SightFile.Decode(File.ReadAllText(FilePath));
        }
        catch (Exception e) when (e is FormatException or System.Text.DecoderFallbackException)
        {
            setAside = LocalFile.SetAside(FilePath);
            return SightData.Empty;
        }
    }
}

/// <summary>What the Home card shows: its line, whether Start is on and whether Try again shows (and is on).</summary>
public sealed record SightCard(string Text, bool StartEnabled, bool RetryShown, bool RetryEnabled);

/// <summary>
/// The active profile's sight-reading as read (docs/ux.md "Sight-reading"): Start waits for a successful read, a failed
/// read is never taken for none saved and allows no save, and a read that finishes after another profile (or another
/// read) was started changes nothing.
/// </summary>
public sealed class SightReads
{
    private readonly ReadGate _gate = new();

    /// <summary>What the last current read (or save) gave; <see cref="SightData.Empty"/> until one succeeds.</summary>
    public SightData Data { get; private set; } = SightData.Empty;

    public bool Loaded { get; private set; }

    public bool Failed { get; private set; }

    public bool Reading { get; private set; }

    /// <summary>A finished excerpt or the metronome switch may be written only after a successful read.</summary>
    public bool CanSave => Loaded && !Failed;

    /// <summary>A read for <paramref name="profileId"/> starts: nothing read counts until it succeeds; earlier reads go stale.</summary>
    public ReadToken Begin(string profileId)
    {
        Data = SightData.Empty;
        Loaded = false;
        Failed = false;
        Reading = true;
        return _gate.Begin(profileId);
    }

    /// <summary>The read gave <paramref name="data"/>; false (and nothing changes) unless it is still current for <paramref name="activeProfileId"/>.</summary>
    public bool Succeeded(ReadToken token, string? activeProfileId, SightData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_gate.IsCurrent(token, activeProfileId))
        {
            return false;
        }

        Data = data;
        Loaded = true;
        Failed = false;
        Reading = false;
        return true;
    }

    /// <summary>The read failed; false (and nothing changes) unless it is still current for <paramref name="activeProfileId"/>.</summary>
    public bool Fail(ReadToken token, string? activeProfileId)
    {
        if (!_gate.IsCurrent(token, activeProfileId))
        {
            return false;
        }

        Loaded = false;
        Failed = true;
        Reading = false;
        return true;
    }

    /// <summary>A save for the active profile wrote <paramref name="data"/>: it is what the file now holds.</summary>
    public void Saved(SightData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Data = data;
        Loaded = true;
        Failed = false;
    }

    /// <summary>The Home card for <paramref name="records"/> (the saved ones and those still being saved).</summary>
    public SightCard Card(IReadOnlyList<SightRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var last = records.OrderByDescending(r => r.FinishedAt).FirstOrDefault();
        var text = Failed ? "Your sight-reading could not be read."
            : !Loaded ? "Reading your sight-reading…"
            : last is null ? string.Create(CultureInfo.InvariantCulture, $"Level {Data.Chosen?.Level ?? 1} · a new excerpt to play at sight")
            : string.Create(CultureInfo.InvariantCulture, $"{Practice.Stars.Text(last.Stars)} · Level {last.Level}");
        return new SightCard(text, CanSave, Failed, Failed && !Reading);
    }
}
