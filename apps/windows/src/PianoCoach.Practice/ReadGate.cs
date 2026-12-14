namespace PianoCoach.Practice;

/// <summary>What an async read was started for: the profile, the piece (or null) and the request's generation.</summary>
public readonly record struct ReadToken(string ProfileId, string? Key, long Generation);

/// <summary>
/// Gives each async read or retry a token; its completion is applied only while that token is still the newest one
/// and its profile and piece are still current. A stale completion (another profile or piece was chosen, or a newer
/// read was started) is dropped: nothing is shown and nothing is written.
/// </summary>
public sealed class ReadGate
{
    private long _generation;

    /// <summary>Starts a read; any read started earlier becomes stale.</summary>
    public ReadToken Begin(string profileId, string? key = null) => new(profileId, key, ++_generation);

    /// <summary>Makes every read started so far stale (a profile or piece was left).</summary>
    public void Invalidate() => _generation++;

    public bool IsCurrent(ReadToken token, string? profileId, string? key = null) =>
        token.Generation == _generation && token.ProfileId == profileId && token.Key == key;
}
