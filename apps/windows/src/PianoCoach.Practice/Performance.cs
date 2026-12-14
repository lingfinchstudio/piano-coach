namespace PianoCoach.Practice;

/// <summary>Performance simulation (P20, docs/ux.md "Performance"): what a performance of a piece plays.</summary>
public static class Performance
{
    /// <summary>
    /// The tempo percent a performance plays at: the piece's target, which is its tempo percent (the ladder's target when the
    /// ladder is on, R11.1), 100 % for a piece with no settings, clamped as in R6.1.
    /// </summary>
    public static int TempoPercent(PieceSettings? settings) =>
        Math.Clamp(settings?.TempoPercent ?? 100, PieceSettings.MinTempo, PieceSettings.MaxTempo);
}
