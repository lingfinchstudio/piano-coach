namespace PianoCoach.App;

/// <summary>The way the practice on the practice screen is graded, as its top bar names it (docs/ux.md Practice screen).</summary>
public enum PracticeModeKind
{
    /// <summary>No practice to name: a performance, or nothing loaded.</summary>
    None,

    /// <summary>Wait mode: the score waits for the right notes.</summary>
    Wait,

    /// <summary>Tempo mode: the score moves at the tempo and timing is graded.</summary>
    Tempo,

    /// <summary>Rhythm only: a tempo run graded on timing alone.</summary>
    Rhythm,
}

/// <summary>
/// The practice screen's status texts (docs/ux.md Practice screen): the active mode and the piano input status. The
/// input status only says whether notes have arrived since the piano connected; being connected is not proof that
/// key presses reach the app.
/// </summary>
internal static class PracticeStatus
{
    /// <summary>
    /// The mode of the practice under way: the run that exists (a tempo or rhythm run, or a wait session), else the
    /// selected mode for the next one. Nothing during a performance.
    /// </summary>
    public static PracticeModeKind ModeOf(bool performing, bool tempoRun, bool rhythmRun, bool waitSession, bool tempoSelected, bool rhythmSelected)
    {
        if (performing)
        {
            return PracticeModeKind.None;
        }

        if (tempoRun)
        {
            return rhythmRun ? PracticeModeKind.Rhythm : PracticeModeKind.Tempo;
        }

        if (waitSession)
        {
            return PracticeModeKind.Wait;
        }

        return rhythmSelected ? PracticeModeKind.Rhythm : tempoSelected ? PracticeModeKind.Tempo : PracticeModeKind.Wait;
    }

    /// <summary>"Wait mode", "Tempo mode" or "Rhythm only"; empty for <see cref="PracticeModeKind.None"/>.</summary>
    public static string ModeLabel(PracticeModeKind mode, bool chinese) => mode switch
    {
        PracticeModeKind.Wait => Strings.Get("WaitMode", chinese),
        PracticeModeKind.Tempo => Strings.Get("TempoMode", chinese),
        PracticeModeKind.Rhythm => Strings.Get("RhythmOnly", chinese),
        _ => "",
    };

    /// <summary>The input status next to the connected piano's name; null while no piano is connected (the pill says so).</summary>
    public static string? InputText(bool connected, int receivedNotes, bool chinese) =>
        !connected ? null : Strings.Get(receivedNotes > 0 ? "InputNotesReceived" : "InputNoNotesYet", chinese);

    /// <summary>The piano pill's accessible name: the device, that it is connected, and whether notes have arrived.</summary>
    public static string PillName(string? device, int receivedNotes, bool chinese) =>
        device is null ? Strings.Get("PianoNotConnected", chinese)
        : Strings.Format(chinese, "PianoInputName", device, InputText(true, receivedNotes, chinese));

    /// <summary>The explanation under the piece page's mode choice: what the selected mode does (rhythm only is a tempo mode).</summary>
    public static string ModeHint(bool tempoSelected, bool rhythmSelected, bool chinese) =>
        Strings.Get(rhythmSelected ? "RhythmModeHint" : tempoSelected ? "TempoModeHint" : "WaitModeHint", chinese);
}
