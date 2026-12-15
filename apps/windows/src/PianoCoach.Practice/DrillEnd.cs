namespace PianoCoach.Practice;

/// <summary>The end of a set on the drill screen, which every drill kind shares: its read notice (with Try again) and Again.</summary>
public readonly record struct DrillEndControls(bool ReadNotice, bool AgainEnabled);

public static class DrillEnd
{
    /// <summary>
    /// Only an Intervals and chords set waits for its own sets: after it, a failed read shows the notice and Again waits until
    /// they are read. Note reading, finding keys and Play it back gate their own Start; the Intervals and chords read never
    /// shows on their end nor holds their Again (M0 #385 R1).
    /// </summary>
    public static DrillEndControls Of(bool intervals, bool intervalSetOpen, bool intervalReadFailed, bool intervalsLoaded) =>
        intervals ? new(!intervalSetOpen && intervalReadFailed, intervalsLoaded) : new(false, true);
}
