namespace PianoCoach.Practice;

/// <summary>A profile's Intervals and chords sets after a load or save. <paramref name="SetAsideAs"/> names the file an unreadable one was moved to, on the call that moved it.</summary>
public sealed record IntervalState(IReadOnlyList<IntervalRecord> Sets, string? SetAsideAs);

/// <summary>
/// <c>intervals-{profile}.json</c> (docs/ux.md "Intervals and chords"), kept like the other drills' sets (<see cref="DrillStore"/>,
/// whose lock, retire and purge it shares, so deleting the profile deletes it): one load or save at a time, also across
/// windows; each save replaces the file whole; an unreadable file is moved aside, never overwritten; once its profile is
/// deleted no save brings it back.
/// </summary>
public sealed class IntervalStore(string path) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; } = Path.GetFullPath(path);

    public Task<IntervalState> LoadAsync() => UpdateAsync(null);

    /// <summary>Adds a finished set; throws <see cref="IOException"/> if the file cannot be read, set aside or saved.</summary>
    public Task<IntervalState> AddAsync(IntervalRecord set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (!IntervalHistory.IsValid(set))
        {
            throw new ArgumentException("The set has values out of range.", nameof(set));
        }

        return UpdateAsync(sets => IntervalHistory.Add(sets, set));
    }

    private async Task<IntervalState> UpdateAsync(Func<IReadOnlyList<IntervalRecord>, IReadOnlyList<IntervalRecord>>? change)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => LocalFile.Locked(DrillStore.MutexName(FilePath), "The Intervals and chords sets are in use by another Piano Coach window. Try again.", () =>
            {
                var sets = Read(out var setAside);
                if (change is not null)
                {
                    if (File.Exists(HistoryStore.RetiredPath(FilePath)))
                    {
                        throw new IOException("This profile was deleted, so the set was not saved.");
                    }

                    sets = change(sets);
                    LocalFile.WriteWhole(FilePath, IntervalHistory.Encode(sets));
                }

                return new IntervalState(sets, setAside);
            })).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private IReadOnlyList<IntervalRecord> Read(out string? setAside)
    {
        setAside = null;
        LocalFile.DeletePartials(FilePath);
        if (!File.Exists(FilePath))
        {
            return [];
        }

        try
        {
            return IntervalHistory.Decode(File.ReadAllText(FilePath));
        }
        catch (Exception e) when (e is FormatException or System.Text.DecoderFallbackException)
        {
            setAside = LocalFile.SetAside(FilePath);
            return [];
        }
    }
}
