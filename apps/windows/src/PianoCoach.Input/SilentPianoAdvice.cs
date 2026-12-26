namespace PianoCoach.Input;

/// <summary>What the silent-piano notice suggests first.</summary>
public enum SilentPianoCause
{
    /// <summary>No particular suspect: the general list (press firmly, other phones or tablets, Bluetooth off and on...).</summary>
    Unknown,

    /// <summary>
    /// The Bluetooth piano is bonded to Windows and Windows made its own Bluetooth MIDI port for it. That driver may be
    /// holding the piano's notes (a hypothesis until checked on a real FP-10), so removing the piano in Windows Settings
    /// and connecting again from the app comes first. The app itself never unpairs or changes Windows' settings.
    /// </summary>
    WindowsDriverMayHoldPiano,
}

/// <summary>Chooses the first suggestion of the silent-piano notice from what is known about the connected piano.</summary>
public static class SilentPianoAdvice
{
    /// <param name="bluetooth">The connection is to a Bluetooth piano (not USB).</param>
    /// <param name="paired">The piano is bonded (paired) to Windows.</param>
    /// <param name="windowsMidiPort">Windows has its own Bluetooth MIDI port for this piano (<see cref="PianoPortMerge"/>).</param>
    public static SilentPianoCause Cause(bool bluetooth, bool paired, bool windowsMidiPort) =>
        bluetooth && paired && windowsMidiPort ? SilentPianoCause.WindowsDriverMayHoldPiano : SilentPianoCause.Unknown;
}
