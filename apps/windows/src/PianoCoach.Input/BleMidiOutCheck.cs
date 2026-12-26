namespace PianoCoach.Input;

/// <summary>
/// Whether a BLE-MIDI piano takes MIDI from this PC. Some pianos (the Roland FP-10) send notes to any connected PC
/// but drop every write from a PC they are not paired with: a write without response "succeeds" locally and nothing
/// sounds; only a write with response shows the refusal (ATT Insufficient Authentication/Encryption). The app does not
/// pair the piano (a bond can bring in Windows' own Bluetooth MIDI driver; key input needs none) and checks the output
/// with one acknowledged, harmless write (All Notes Off on channel 1); an unpaired FP-10's demo then plays on the PC.
/// </summary>
public static class BleMidiOutCheck
{
    /// <summary>ATT error codes meaning the piano wants a paired (encrypted) link.</summary>
    public const byte InsufficientAuthentication = 0x05;
    public const byte InsufficientEncryption = 0x0F;

    /// <summary>
    /// ATT error codes meaning the characteristic does not take writes with response at all (Write Not Permitted,
    /// Request Not Supported). Such a piano only takes writes without response, so the check cannot tell and the demo
    /// is given to it.
    /// </summary>
    public const byte WriteNotPermitted = 0x03;
    public const byte RequestNotSupported = 0x06;

    /// <summary>
    /// The problem shown for the check write's outcome, or null if the demo can play on the piano. Only a success or an
    /// unsupported acknowledged write counts as usable; any other failure (another ATT error, or a failed status
    /// without one, such as access denied) keeps its reason so the demo plays on the PC.
    /// </summary>
    public static string? Problem(bool success, bool reachable, byte? protocolError, bool paired, string? status = null) =>
        success ? null
        : !reachable ? "it did not answer a test MIDI write"
        : protocolError is InsufficientAuthentication or InsufficientEncryption
            ? paired ? "it refuses MIDI from this PC even though it is paired" : "it only takes MIDI from a paired PC, and this app does not pair it (key input works without pairing)"
        : protocolError is WriteNotPermitted or RequestNotSupported ? null
        : protocolError is byte code ? $"it rejected a test MIDI write (ATT error 0x{code:X2})"
        : $"a test MIDI write failed ({status ?? "no error code"})";
}
