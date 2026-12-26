namespace PianoCoach.Practice;

/// <summary>A practice setting that can change while a practice runs (docs/ux.md "When changes apply").</summary>
public enum PracticeSetting
{
    /// <summary>The clean passes in a row to reach (More).</summary>
    Goal,

    /// <summary>Left, right or both hands (toolbar).</summary>
    Hands,

    /// <summary>The whole piece or a measure range (toolbar).</summary>
    Section,

    /// <summary>The tempo percent (toolbar).</summary>
    Tempo,

    /// <summary>Wait or tempo mode.</summary>
    Mode,

    /// <summary>Tempo ladder, practise in chunks or hands in turn (More).</summary>
    PractiseKind,

    /// <summary>The metronome (More); it never rebuilds the practice, its clicks are planned at a start (R14.7).</summary>
    Metronome,
}

/// <summary>The kind of practice running when a setting changes.</summary>
public enum RunKind
{
    /// <summary>No practice is running (none set up, or it has finished).</summary>
    None,

    /// <summary>A plain wait-mode session.</summary>
    Wait,

    /// <summary>A plain tempo-mode run.</summary>
    Tempo,

    /// <summary>A tempo ladder (R11).</summary>
    Ladder,

    /// <summary>A wait-mode session practised in chunks (R12).</summary>
    Chunks,

    /// <summary>A wait-mode session with hands in turn (R13).</summary>
    HandsInTurn,
}

/// <summary>When a changed setting takes effect.</summary>
public enum ChangeApplies
{
    /// <summary>At once: the practice is set up again now (or, for the goal, changed in place).</summary>
    Now,

    /// <summary>
    /// From the next pass ("下一遍生效" / "Applies next pass"): the pass under way keeps its settings. For a plain tempo
    /// run this is the next run; for the metronome in a ladder, its next count-in.
    /// </summary>
    NextPass,

    /// <summary>At the next start or Restart ("下次开始生效" / "Applies at next start").</summary>
    NextStart,
}

/// <summary>
/// The "When changes apply" table of docs/ux.md (M0 #112 R1, R11.5, R12.6, R13.5, R14.7): one rule per setting, so the
/// toolbar never changes the note being played.
/// </summary>
public static class ChangeTiming
{
    /// <summary>When a change of <paramref name="setting"/> takes effect.</summary>
    /// <param name="setting">The changed setting.</param>
    /// <param name="run">The practice running.</param>
    /// <param name="midPass">A pass (or tempo run) has started and not ended.</param>
    /// <param name="begun">The practice has begun: a pass started, a pass ended or a ladder pass was played.</param>
    public static ChangeApplies When(PracticeSetting setting, RunKind run, bool midPass, bool begun)
    {
        begun |= midPass;
        if (run == RunKind.None)
        {
            return ChangeApplies.Now;
        }

        if (setting == PracticeSetting.Metronome)
        {
            if (!begun)
            {
                return ChangeApplies.Now;
            }

            return run == RunKind.Ladder ? ChangeApplies.NextPass : ChangeApplies.NextStart;
        }

        if (run is RunKind.Ladder or RunKind.Chunks or RunKind.HandsInTurn || setting == PracticeSetting.PractiseKind)
        {
            return begun ? ChangeApplies.NextStart : ChangeApplies.Now;
        }

        if (run == RunKind.Wait && setting == PracticeSetting.Goal)
        {
            return ChangeApplies.Now; // the goal is checked when a pass ends, so it changes in place (M0 #112 R1)
        }

        return midPass ? ChangeApplies.NextPass : ChangeApplies.Now;
    }

    /// <summary>The later of two pending changes: the next start waits longer than the next pass.</summary>
    public static ChangeApplies? Later(ChangeApplies? pending, ChangeApplies change) =>
        pending is { } p && p > change ? p : change;
}
