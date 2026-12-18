using NAudio.CoreAudioApi;
using NAudio.Wave;
using PianoCoach.Playback;

namespace PianoCoach.App;

/// <summary>
/// The sampled grand piano (W46) on the default audio device through WASAPI (shared mode, about 20 ms): Demo, Listen,
/// quick fixes and the computer / on-screen keyboard echo. <see cref="OpenAsync"/> falls back to the Windows GS synth.
/// </summary>
public sealed class SampledPianoOutput : IDemoOutput, IDisposable
{
    /// <summary>The samples, next to the app (copied from apps\windows\assets\piano).</summary>
    public static string SamplesDir => Path.Combine(AppContext.BaseDirectory, "Piano");

    private static readonly Lazy<Task<PianoBank>> Bank = new(() => Task.Run(() => PianoBank.Load(SamplesDir)));

    private readonly PianoSynth _synth;
    private readonly WasapiOut _out;
    private readonly object _gate = new();
    private Action<Exception>? _onStopped;
    private Exception? _stopped;
    private bool _disposed;

    private SampledPianoOutput(PianoBank bank)
    {
        using var devices = new MMDeviceEnumerator();
        var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var format = device.AudioClient.MixFormat;
        _synth = new PianoSynth(bank, format.SampleRate);
        _out = new WasapiOut(device, AudioClientShareMode.Shared, true, 20);
        _out.PlaybackStopped += (_, e) => Stop(e.Exception ?? new IOException("The audio device stopped playing."));
        try
        {
            _out.Init(new Provider(_synth, format.SampleRate, format.Channels));
            _out.Play();
        }
        catch
        {
            _out.Dispose();
            throw;
        }
    }

    /// <summary>The sampled piano, or the Windows GS synth when the samples or the audio device cannot be opened.</summary>
    public static Task<IDemoOutput> OpenAsync() => PianoSound.OpenAsync(
        async () =>
        {
            var bank = await Bank.Value;
            var sampled = await Task.Run(() => new SampledPianoOutput(bank));
            var output = new FailoverOutput(sampled, SynthOutput.OpenAsync, Failed);
            sampled.OnStopped(output.Fail);
            return (IDemoOutput)output;
        },
        SynthOutput.OpenAsync,
        Failed);

    private static void Failed(Exception ex) => AppLog.Current.Error("Piano sound", ex);

    public void NoteOn(int pitch) => NoteOn(pitch, PianoCoach.Score.PlaybackNote.UnmarkedVelocity);

    public void NoteOn(int pitch, int velocity) => _synth.NoteOn(pitch, velocity);

    public void NoteOff(int pitch) => _synth.NoteOff(pitch);

    public void Sustain(bool down) => _synth.Sustain(down);

    public void AllNotesOff() => _synth.AllNotesOff();

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
        _out.Dispose();
    }

    // The playback thread ended on its own (NAudio catches its exceptions and reports them only here).
    private void Stop(Exception cause)
    {
        Action<Exception>? handler;
        lock (_gate)
        {
            if (_disposed || _stopped is not null)
            {
                return;
            }
            _stopped = cause;
            handler = _onStopped;
        }
        handler?.Invoke(cause);
    }

    private void OnStopped(Action<Exception> handler)
    {
        Exception? already;
        lock (_gate)
        {
            _onStopped = handler;
            already = _stopped;
        }
        if (already is not null)
        {
            handler(already);
        }
    }

    // The synth's mono frames, copied to every channel of the device's float mix format.
    private sealed class Provider(PianoSynth synth, int rate, int channels) : ISampleProvider
    {
        private float[] _mono = [];

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);

        public int Read(float[] buffer, int offset, int count)
        {
            var frames = count / channels;
            if (_mono.Length < frames)
            {
                _mono = new float[frames];
            }

            synth.Render(_mono.AsSpan(0, frames));
            for (var i = 0; i < frames; i++)
            {
                for (var c = 0; c < channels; c++)
                {
                    buffer[offset + (i * channels) + c] = _mono[i];
                }
            }
            return frames * channels;
        }
    }
}
