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

    /// <summary>The first suggestion for a silent piano, also counting a refused direct route (<see cref="DriverHoldsPiano"/>).</summary>
    /// <param name="gattStatus">The direct route's failed lookup status name, or null if it was not refused.</param>
    public static SilentPianoCause Cause(bool bluetooth, bool paired, bool windowsMidiPort, string? gattStatus) =>
        bluetooth && DriverHoldsPiano(gattStatus, paired, windowsMidiPort) ? SilentPianoCause.WindowsDriverMayHoldPiano
            : Cause(bluetooth, paired, windowsMidiPort);

    /// <summary>
    /// Whether Windows' Bluetooth MIDI driver probably holds the piano's MIDI service: the direct route's service or
    /// characteristic lookup was refused with AccessDenied (seen on a real FP-10 bound to the driver), or the piano was
    /// Unreachable although it is paired, and Windows has its own MIDI port for it. Windows' port may still deliver
    /// notes, so at connect time this only means the direct route is unavailable; the advice to remove the pairing waits
    /// for silence (<see cref="SilentPianoWatcher"/>). Whether removing it frees the piano is unverified on a real FP-10.
    /// </summary>
    /// <param name="gattStatus">The failed lookup's GattCommunicationStatus name, or null if the lookup succeeded.</param>
    public static bool DriverHoldsPiano(string? gattStatus, bool paired, bool windowsMidiPort) =>
        windowsMidiPort && (gattStatus == "AccessDenied" || (gattStatus == "Unreachable" && paired));
}
