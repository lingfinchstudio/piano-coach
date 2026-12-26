using Windows.Devices.Midi;

namespace PianoCoach.App;

/// <summary>
/// Count-in and metronome clicks on the Microsoft GS Wavetable Synth's percussion channel (wood blocks). Clicks never
/// affect grading (R6.3). When <paramref name="silent"/> (fake-piano test mode) no audio device is opened and clicks
/// are only counted. Use from the UI thread.
/// </summary>
public sealed class Metronome(bool silent) : IDisposable
{
    private const byte Percussion = 9;
    private const byte AccentNote = 76; // Hi Wood Block
    private const byte BeatNote = 77;   // Low Wood Block

    private MidiSynthesizer? _synth;
    private bool _disposed;

    /// <summary>Clicks given so far.</summary>
    public int Clicks { get; private set; }

    /// <summary>Opens the synthesizer once. Returns an error message if it is not available; clicks are then silent.</summary>
    public async Task<string?> OpenAsync()
    {
        if (silent || _synth is not null)
        {
            return null;
        }

        try
        {
            var synth = await MidiSynthesizer.CreateAsync();
            if (synth is null)
            {
                return Strings.Get("NMetronomeNoSynth");
            }

            if (_disposed || _synth is not null)
            {
                synth.Dispose();
            }
            else
            {
                _synth = synth;
            }

            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return Strings.Format("NMetronomeSilent", ex.Message);
        }
    }

    public void Click(bool accent)
    {
        Clicks++;
        var note = accent ? AccentNote : BeatNote;
        _synth?.SendMessage(new MidiNoteOnMessage(Percussion, note, accent ? (byte)110 : (byte)85));
        _synth?.SendMessage(new MidiNoteOffMessage(Percussion, note, 0));
    }

    public void ResetCount() => Clicks = 0;

    public void Dispose()
    {
        _disposed = true;
        _synth?.Dispose();
        _synth = null;
    }
}
