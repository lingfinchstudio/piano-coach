using PianoCoach.Playback;

namespace PianoCoach.Tests;

/// <summary>W46: the sampled piano, rendered offline from the shipped Salamander samples.</summary>
public class PianoSynthTests
{
    private const int Rate = 32000;

    private static readonly (int Velocity, int Layer)[] LayerOfVelocity = [(1, 0), (48, 0), (49, 1), (72, 1), (73, 2), (100, 2), (101, 3), (127, 3)];
    private static readonly int[] Velocities = [30, 60, 90, 127];

    private static readonly Lazy<PianoBank> Bank = new(() => PianoBank.Load(
        Path.Combine(Path.GetDirectoryName(FixtureTests.FixturesDir)!, "apps", "windows", "assets", "piano")));

    private static float[] Render(PianoSynth synth, double seconds)
    {
        var buffer = new float[(int)(seconds * Rate)];
        // Small blocks, like the audio thread.
        for (var i = 0; i < buffer.Length; i += 256)
        {
            synth.Render(buffer.AsSpan(i, Math.Min(256, buffer.Length - i)));
        }
        return buffer;
    }

    private static double Rms(ReadOnlySpan<float> x)
    {
        double sum = 0;
        foreach (var v in x)
        {
            sum += v * v;
        }
        return Math.Sqrt(sum / x.Length);
    }

    /// <summary>The fundamental near <paramref name="expected"/> Hz, by autocorrelation with parabolic interpolation.</summary>
    private static double Frequency(float[] x, double expected)
    {
        var lo = (int)(Rate / (expected * 1.25));
        var hi = (int)(Rate / (expected * 0.8)) + 1;
        var r = new double[hi + 2];
        for (var lag = lo - 1; lag <= hi + 1; lag++)
        {
            double s = 0;
            for (var i = 0; i + lag < x.Length; i++)
            {
                s += x[i] * x[i + lag];
            }
            r[lag] = s;
        }

        var best = lo;
        for (var lag = lo; lag <= hi; lag++)
        {
            if (r[lag] > r[best])
            {
                best = lag;
            }
        }

        var denom = r[best - 1] - (2 * r[best]) + r[best + 1];
        var shift = denom == 0 ? 0 : 0.5 * (r[best - 1] - r[best + 1]) / denom;
        return Rate / (best + shift);
    }

    private static float[] Note(int pitch, int velocity = 90, double seconds = 0.6)
    {
        var synth = new PianoSynth(Bank.Value, Rate);
        synth.NoteOn(pitch, velocity);
        return Render(synth, seconds);
    }

    private static double Cents(double f, double reference) => 1200 * Math.Log2(f / reference);

    private static double Equal(int pitch) => 440 * Math.Pow(2, (pitch - 69) / 12.0);

    [Theory]
    [InlineData(45)] // A2, recorded
    [InlineData(60)] // C4, recorded
    [InlineData(69)] // A4, recorded
    [InlineData(61)] // C#4, a semitone above C4
    [InlineData(68)] // G#4, a semitone below A4
    [InlineData(70)] // A#4, a semitone above A4
    public void EachKeySoundsItsPitch(int pitch)
    {
        var f = Frequency(Note(pitch)[(Rate / 5)..(Rate / 2)], Equal(pitch));

        // The recordings are stretch-tuned (Android measured A2 -5 … C7 +23 cents); the middle is within a few cents.
        Assert.InRange(Cents(f, Equal(pitch)), -15, 15);
    }

    [Theory]
    [InlineData(60, 61)]
    [InlineData(69, 70)]
    [InlineData(69, 68)]
    public void AShiftedKeyIsOneSemitoneFromItsRecordedNote(int recorded, int shifted)
    {
        var root = Frequency(Note(recorded)[(Rate / 5)..(Rate / 2)], Equal(recorded));
        var key = Frequency(Note(shifted)[(Rate / 5)..(Rate / 2)], Equal(shifted));

        Assert.InRange(Cents(key, root), (100 * (shifted - recorded)) - 2, (100 * (shifted - recorded)) + 2);
    }

    [Fact]
    public void ReleasedKeysAreDampedUnlessTheSustainPedalHoldsThem()
    {
        var dry = new PianoSynth(Bank.Value, Rate);
        dry.NoteOn(60, 90);
        var held = Rms(Render(dry, 0.3).AsSpan(Rate / 5));
        dry.NoteOff(60);
        var after = Render(dry, 0.7);
        Assert.True(Rms(after.AsSpan(Rate * 45 / 100, Rate / 10)) < held / 1000, "a released key is damped");
        Assert.Equal(0, dry.Sounding);

        var pedal = new PianoSynth(Bank.Value, Rate);
        pedal.Sustain(true);
        pedal.NoteOn(60, 90);
        Render(pedal, 0.3);
        pedal.NoteOff(60);
        var sustained = Rms(Render(pedal, 0.4).AsSpan(Rate / 4));
        Assert.True(sustained > held / 4, $"the pedal holds the string ({sustained} vs {held})");

        pedal.Sustain(false);
        Assert.True(Rms(Render(pedal, 0.7).AsSpan(Rate * 45 / 100, Rate / 10)) < held / 1000, "lifting the pedal damps it");
        Assert.Equal(0, pedal.Sounding);
    }

    [Fact]
    public void AKeyStillDownIsNotDampedByThePedalLifting()
    {
        var synth = new PianoSynth(Bank.Value, Rate);
        synth.Sustain(true);
        synth.NoteOn(60, 90);
        Render(synth, 0.2);
        synth.Sustain(false);
        Render(synth, 0.3);

        Assert.Equal(1, synth.Sounding);
    }

    [Fact]
    public void HarderKeysAreLouderAndUseLouderLayers()
    {
        Assert.Equal(LayerOfVelocity.Select(p => p.Layer), LayerOfVelocity.Select(p => PianoBank.LayerOf(p.Velocity)));

        var levels = Velocities.Select(v => Rms(Note(60, v, 0.3))).ToList();

        for (var i = 1; i < levels.Count; i++)
        {
            Assert.True(levels[i] > levels[i - 1] * 1.1, $"velocity steps get louder: {string.Join(", ", levels)}");
        }
    }

    [Fact]
    public void AllNotesOffSilencesHeldAndPedalledNotes()
    {
        var synth = new PianoSynth(Bank.Value, Rate);
        synth.Sustain(true);
        foreach (var p in new[] { 48, 60, 64, 67, 96 })
        {
            synth.NoteOn(p, 100);
        }
        synth.NoteOff(48);
        Render(synth, 0.2);

        synth.AllNotesOff();
        var tail = Render(synth, 0.3);

        Assert.True(Rms(tail.AsSpan(Rate / 5)) < 1e-4);
        Assert.Equal(0, synth.Sounding);

        synth.NoteOn(60, 90);
        synth.NoteOff(60);
        Render(synth, 0.7);
        Assert.Equal(0, synth.Sounding); // the pedal is up again
    }

    [Fact]
    public void ManyNotesTakeTheOldestVoiceAndStayInRange()
    {
        var synth = new PianoSynth(Bank.Value, Rate);
        for (var p = 30; p < 30 + PianoSynth.Voices + 10; p++)
        {
            synth.NoteOn(p, 127);
        }

        var x = Render(synth, 0.2);

        Assert.Equal(PianoSynth.Voices, synth.Sounding);
        Assert.All(x, v => Assert.InRange(v, -1f, 1f));
    }

    [Fact]
    public void RenderingIsDeterministic()
    {
        float[] Play()
        {
            var synth = new PianoSynth(Bank.Value, 48000);
            synth.NoteOn(60, 80);
            synth.NoteOn(64, 100);
            var buffer = new float[24000];
            synth.Render(buffer);
            return buffer;
        }

        Assert.Equal(Play(), Play());
    }

    [Fact]
    public void EveryKeyOfThePianoSounds()
    {
        for (var p = 21; p <= 108; p++)
        {
            Assert.True(Rms(Note(p, 90, 0.15)) > 1e-3, $"key {p} is silent");
        }
    }

    [Fact]
    public void MissingSamplesFailToLoad()
    {
        var dir = Directory.CreateTempSubdirectory("piano-bank-");
        try
        {
            Assert.ThrowsAny<Exception>(() => PianoBank.Load(dir.FullName));
            File.WriteAllText(Path.Combine(dir.FullName, PianoBank.FileName(0, 0)), "not ogg");
            Assert.ThrowsAny<Exception>(() => PianoBank.Load(dir.FullName));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task TheGsSynthPlaysWhenThePianoCannotOpen()
    {
        var fallback = new SilentDemoOutput();
        Exception? logged = null;

        var output = await PianoSound.OpenAsync(
            () => Task.FromException<IDemoOutput>(new FileNotFoundException("000_0.ogg")),
            () => Task.FromResult<IDemoOutput>(fallback),
            ex => logged = ex);

        Assert.Same(fallback, output);
        Assert.IsType<FileNotFoundException>(logged);

        var sampled = new SilentDemoOutput();
        Assert.Same(sampled, await PianoSound.OpenAsync(() => Task.FromResult<IDemoOutput>(sampled), () => throw new InvalidOperationException(), _ => { }));
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2201", Justification = "Simulates the runtime's OOM.")]
    public async Task FatalErrorsInsideAggregatesAreNotHiddenByTheFallback()
    {
        var fallback = new RecordingOutput();
        await Assert.ThrowsAsync<AggregateException>(() => PianoSound.OpenAsync(
            () => Task.FromException<IDemoOutput>(new AggregateException(new IOException(), new OutOfMemoryException())),
            () => Task.FromResult<IDemoOutput>(fallback),
            _ => { }));
        await Assert.ThrowsAsync<AggregateException>(() => PianoSound.OpenAsync(
            () => Task.FromException<IDemoOutput>(new AggregateException(new OperationCanceledException())),
            () => Task.FromResult<IDemoOutput>(fallback),
            _ => { }));
    }

    [Fact]
    public async Task AStoppedDeviceIsReportedAndLaterNotesPlayOnTheGsSynth()
    {
        var piano = new RecordingOutput();
        var gs = new RecordingOutput();
        var reasons = new List<Exception>();
        using var output = new FailoverOutput(piano, () => Task.FromResult<IDemoOutput>(gs), reasons.Add);

        output.NoteOn(60, 80);
        var stopped = new IOException("device removed");
        output.Fail(stopped);
        output.Fail(new IOException("again"));
        await output.Switched;
        output.NoteOn(62, 80);
        output.NoteOff(62);

        Assert.Equal(["on 60"], piano.Log);
        Assert.Equal(["on 62", "off 62"], gs.Log);
        Assert.Same(stopped, output.Failure);
        Assert.Equal([stopped], reasons);
    }

    [Fact]
    public async Task NotesAreDroppedWhenTheGsSynthCannotOpenEither()
    {
        var piano = new RecordingOutput();
        var reasons = new List<Exception>();
        using var output = new FailoverOutput(piano, () => Task.FromException<IDemoOutput>(new InvalidOperationException("no GS")), reasons.Add);

        output.Fail(new IOException("device removed"));
        await output.Switched;
        output.NoteOn(60);

        Assert.Empty(piano.Log);
        Assert.Equal(2, reasons.Count);
        Assert.IsType<InvalidOperationException>(reasons[1]);
    }

    private sealed class RecordingOutput : IDemoOutput
    {
        public List<string> Log { get; } = [];

        public void NoteOn(int pitch) => Log.Add($"on {pitch}");

        public void NoteOff(int pitch) => Log.Add($"off {pitch}");
    }
}
