namespace PianoCoach.Practice;

/// <summary>
/// Whether a played note reaches the practice (the window's OnPlayed gate) and, if not, why: the one place that names
/// the reason, so the input log can say where a note stopped.
/// </summary>
public static class PracticeInputGate
{
    /// <summary>Null if a played note is graded now; otherwise why it is ignored, for the log.</summary>
    public static string? WhyIgnored(bool demoActive, bool loading, bool hasPractice, bool paused, bool finished) =>
        demoActive ? "a demo is playing"
        : loading ? "a score is loading"
        : !hasPractice ? "no practice is running"
        : paused ? "the practice is paused"
        : finished ? "the practice is finished"
        : null;
}
