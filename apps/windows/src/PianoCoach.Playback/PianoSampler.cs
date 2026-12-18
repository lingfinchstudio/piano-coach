using System.Collections.Concurrent;

namespace PianoCoach.Playback;

/// <summary>One recorded note: mono 16-bit PCM at <paramref name="Rate"/> Hz.</summary>
public sealed record PianoSample(short[] Pcm, int Rate);

/// <summary>
/// The app's piano (W46): a trimmed Salamander Grand Piano V3 (CC BY 3.0), the same 120 samples as Android AN37 —
/// 30 recorded notes (A0, C1, D#1 … C8, every third key) × 4 velocity layers (v4, v8, v12, v16), files
/// <c>&lt;midi&gt;_&lt;layer&gt;.ogg</c>. The keys between are pitch-shifted by a semitone from the nearest recorded one.
/// </summary>
public sealed class PianoBank
{
    public const int Roots = 30;
    public const int Layers = 4;
    public const int Lowest = 21;

    /// <summary>The highest velocity each layer plays.</summary>
    public static readonly int[] LayerTop = [48, 72, 100, 127];

    private readonly PianoSample[] _samples;

    public PianoBank(IReadOnlyList<PianoSample> samples)
    {
        if (samples.Count != Roots * Layers)
        {
            throw new ArgumentException($"A piano bank has {Roots * Layers} samples, not {samples.Count}.", nameof(samples));
        }

        _samples = [.. samples];
    }

    public PianoSample At(int root, int layer) => _samples[(root * Layers) + layer];

    /// <summary>The recorded note that plays <paramref name="pitch"/> (at most a semitone away inside A0–C8).</summary>
    public static int RootOf(int pitch) => Math.Clamp((pitch - Lowest + 1) / 3, 0, Roots - 1);

    public static int RootPitch(int root) => Lowest + (3 * root);

    public static int LayerOf(int velocity)
    {
        var layer = 0;
        while (layer < Layers - 1 && velocity > LayerTop[layer])
        {
            layer++;
        }
        return layer;
    }

    public static string FileName(int root, int layer) => FormattableString.Invariant($"{RootPitch(root):000}_{layer}.ogg");

    /// <summary>Decodes the 120 samples in <paramref name="dir"/>; any missing or unreadable file throws.</summary>
    public static PianoBank Load(string dir)
    {
        var samples = new PianoSample[Roots * Layers];
        Parallel.For(0, samples.Length, i => samples[i] = Decode(Path.Combine(dir, FileName(i / Layers, i % Layers))));
        return new PianoBank(samples);
    }

    private static PianoSample Decode(string path)
    {
        using var reader = new NVorbis.VorbisReader(path);
        var channels = reader.Channels;
        var pcm = new List<short>((int)Math.Min(reader.TotalSamples, 1 << 20));
        var buffer = new float[4096 * channels];
        int read;
        while ((read = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i + channels <= read; i += channels)
            {
                float sum = 0;
                for (var c = 0; c < channels; c++)
                {
                    sum += buffer[i + c];
                }
                pcm.Add((short)Math.Clamp(MathF.Round(sum / channels * 32767f), -32768, 32767));
            }
        }

        if (pcm.Count < 2)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} has no sound.");
        }

        return new PianoSample([.. pcm], reader.SampleRate);
    }
}

/// <summary>
/// A small polyphonic sample player for <see cref="PianoBank"/> (W46; the same rules as Android AN37's engine):
/// velocity picks the layer and scales it, a released key is damped in 60 ms unless the sustain pedal (CC64) holds it,
/// keys from F6 up have no dampers, a key struck again damps its old string, and the oldest of 48 voices is taken when
/// all are sounding. Notes come from any thread; <see cref="Render"/> runs on the audio thread (or offline in tests).
/// </summary>
public sealed class PianoSynth(PianoBank bank, int rate)
{
    public const int Voices = 48;
    public const int FirstUndamped = 89; // F6

    private enum Kind
    {
        On,
        Off,
        Pedal,
        AllOff,
    }

    private readonly record struct Command(Kind Kind, int Pitch, int Velocity);

    private sealed class Voice
    {
        public int Pitch = -1;
        public bool Held;
        public bool Sustained;
        public float Gain;
        public float Amp;
        public float Release;
        public long Age;
        public PianoSample? Sample;
        public double Pos;
        public double Step;
    }

    private readonly ConcurrentQueue<Command> _commands = new();
    private readonly Voice[] _voices = [.. Enumerable.Range(0, Voices).Select(_ => new Voice())];
    private long _clock;
    private bool _pedal;

    public int Rate => rate;

    public void NoteOn(int pitch, int velocity) => _commands.Enqueue(new(Kind.On, pitch, Math.Clamp(velocity, 1, 127)));

    public void NoteOff(int pitch) => _commands.Enqueue(new(Kind.Off, pitch, 0));

    public void Sustain(bool down) => _commands.Enqueue(new(Kind.Pedal, down ? 1 : 0, 0));

    /// <summary>Lifts the pedal and damps every string within about 20 ms.</summary>
    public void AllNotesOff() => _commands.Enqueue(new(Kind.AllOff, 0, 0));

    /// <summary>Voices still sounding (after the last <see cref="Render"/>).</summary>
    public int Sounding => _voices.Count(v => v.Pitch >= 0);

    /// <summary>Applies the notes sent so far, then fills <paramref name="mono"/> with the next frames.</summary>
    public void Render(Span<float> mono)
    {
        while (_commands.TryDequeue(out var c))
        {
            Apply(c);
        }

        for (var i = 0; i < mono.Length; i++)
        {
            float s = 0;
            foreach (var v in _voices)
            {
                if (v.Pitch >= 0)
                {
                    s += Frame(v);
                }
            }
            // Soft limit: linear at normal levels, never past full scale with many loud notes.
            mono[i] = MathF.Tanh(s * 0.7f);
        }
    }

    private float FastRelease => MathF.Exp(-1f / (0.02f * rate));

    private void Apply(Command c)
    {
        switch (c.Kind)
        {
            case Kind.Pedal:
                _pedal = c.Pitch != 0;
                if (!_pedal)
                {
                    foreach (var v in _voices.Where(v => v.Sustained))
                    {
                        v.Held = v.Sustained = false;
                    }
                }
                break;
            case Kind.AllOff:
                _pedal = false;
                foreach (var v in _voices)
                {
                    v.Held = v.Sustained = false;
                    v.Release = FastRelease;
                }
                break;
            case Kind.Off:
                foreach (var v in _voices.Where(v => v.Pitch == c.Pitch && v.Held))
                {
                    if (_pedal)
                    {
                        v.Sustained = true;
                    }
                    else
                    {
                        v.Held = false;
                    }
                }
                break;
            default:
                Strike(c.Pitch, c.Velocity);
                break;
        }
    }

    private static float Frame(Voice v)
    {
        var pcm = v.Sample!.Pcm;
        var i = (int)v.Pos;
        if (i + 1 >= pcm.Length)
        {
            v.Pitch = -1;
            return 0;
        }

        var f = (float)(v.Pos - i);
        var x = (pcm[i] + ((pcm[i + 1] - pcm[i]) * f)) * (1f / 32768f);
        v.Pos += v.Step;
        var y = x * v.Amp * v.Gain;
        if (!v.Held)
        {
            v.Amp *= v.Release;
            if (v.Amp < 1e-4f)
            {
                v.Pitch = -1;
            }
        }
        return y;
    }

    private void Strike(int pitch, int velocity)
    {
        // A key struck again: its old string is damped quickly, as the hammer would.
        foreach (var v in _voices.Where(v => v.Pitch == pitch))
        {
            v.Held = v.Sustained = false;
            v.Release = FastRelease;
        }

        var slot = _voices.FirstOrDefault(v => v.Pitch < 0) ?? _voices.MinBy(v => v.Age)!;
        var root = PianoBank.RootOf(pitch);
        var layer = PianoBank.LayerOf(velocity);
        var sample = bank.At(root, layer);
        slot.Pitch = pitch;
        slot.Held = true;
        slot.Sustained = false;
        slot.Amp = 1;
        slot.Age = ++_clock;
        slot.Sample = sample;
        slot.Pos = 0;
        slot.Step = (double)sample.Rate / rate * Math.Pow(2, (pitch - PianoBank.RootPitch(root)) / 12.0);
        slot.Gain = 0.5f + (0.5f * velocity / PianoBank.LayerTop[layer]);
        var releaseSeconds = pitch >= FirstUndamped ? 3f : 0.06f;
        slot.Release = MathF.Exp(-1f / (releaseSeconds * rate));
    }
}

/// <summary>
/// The sampled piano (<see cref="PianoBank"/>), or <paramref name="fallback"/> (the Windows GS synth) when it cannot be
/// opened: missing or broken samples, or no audio device. <paramref name="failed"/> hears why.
/// </summary>
public static class PianoSound
{
    public static async Task<IDemoOutput> OpenAsync(Func<Task<IDemoOutput>> sampled, Func<Task<IDemoOutput>> fallback, Action<Exception> failed)
    {
        try
        {
            return await sampled();
        }
        catch (Exception ex) when (!PianoCoach.Score.ParallelParse.IsFatal(ex))
        {
            failed(ex);
            return await fallback();
        }
    }
}
