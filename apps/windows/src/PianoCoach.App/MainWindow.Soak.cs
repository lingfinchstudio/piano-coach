using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml.Media;
using PianoCoach.Input;
using PianoCoach.Practice;
using PianoCoach.Score;

namespace PianoCoach.App;

/// <summary>
/// Test mode only (fake piano): PIANOCOACH_SOAK_RUN=&lt;json path&gt; opens every built-in piece (ST-3), follows its pages to
/// the end, zooms in and back, plays one wait-mode pass on the fake piano and closes it, through the same methods the
/// buttons and the piano use, then writes what it did there (tests/ui/SoakE2E.ps1). PIANOCOACH_SOAK_CATALOG=&lt;folder&gt;
/// soaks the score files in that folder instead (a broken one must fail, named).
/// <para>Every step has 10 s. A thread outside the UI thread watches the step: one that has not finished in time (a hang,
/// even of the UI thread itself) writes the run as failed, naming the piece and the step. Memory gate (ST-3, as confirmed
/// by Product): private bytes after a forced full collection. After a warm-up (the first piece, the largest, the first
/// again; pooled buffers and the native heap keep the largest piece's high-water mark) the first piece is opened 3 times,
/// each from the smallest other piece, and the median is the baseline; after the run it is opened 3 more times and that median must stay within 1.5× of the
/// baseline. Cold first-open memory is outside the gate (the open budgets cover it). The managed heap is reported only.
/// A second check fails if, with the first piece open again, any other piece's score, timeline or practice is still
/// held.</para>
/// </summary>
public sealed partial class MainWindow
{
    private const int SoakStepMs = 10_000;
    private const int SoakStartMs = 120_000;

    private string _soakStep = "start";
    private long _soakStepUntil;
    private readonly List<(string Step, long At)> _soakSteps = [];

    private static string? SoakRunPath =>
        MidiInputService.FakePianoEnabled && Environment.GetEnvironmentVariable("PIANOCOACH_SOAK_RUN") is { Length: > 0 } path ? path : null;

    private void StartSoakRun()
    {
        if (SoakRunPath is not { } path)
        {
            return;
        }

        EventHandler<object>? first = null;
        first = (_, _) =>
        {
            CompositionTarget.Rendering -= first;
            _ = SoakRunAsync(path);
        };
        CompositionTarget.Rendering += first;
    }

    /// <summary>Starts a step of <paramref name="piece"/>: it has <paramref name="ms"/> to finish (until the next one starts).</summary>
    private void SoakStep(string piece, string step, int ms = SoakStepMs)
    {
        Volatile.Write(ref _soakStep, $"{piece}: {step}");
        _soakSteps.Add((step, Stopwatch.GetTimestamp()));
        Interlocked.Exchange(ref _soakStepUntil, Stopwatch.GetTimestamp() + (ms * Stopwatch.Frequency / 1000));
    }

    private static double SoakMemoryMb()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        return Math.Round(process.PrivateMemorySize64 / 1048576.0, 1);
    }

    private async Task SoakRunAsync(string path)
    {
        Score.Drawn += d => _perfDraws.Add(d);
        Score.LaidOut += started => _perfLayouts.Add((started, Stopwatch.GetTimestamp(), Score.Generation));
        var pieces = new List<Dictionary<string, object?>>();
        var expected = 0;
        double? firstMb = null, lastMb = null, firstManagedMb = null, lastManagedMb = null, againMb = null, againManagedMb = null;
        double? baselineMb = null, cyclesMedianMb = null;
        var baselineCyclesMb = new List<double>();
        var cyclesMb = new List<double>();
        async Task<double> ReopenMedianAsync(ScoreEntry entry, List<double> samples)
        {
            for (var cycle = 0; cycle < 3; cycle++)
            {
                await SoakPieceAsync(entry);
                samples.Add(SoakMemoryMb());
            }

            return samples.Order().ElementAt(1);
        }
        var opened = new List<(string Title, WeakReference Score, WeakReference Timeline, WeakReference Session)>();
        static IEnumerable<(string What, object? Target)> Held(List<(string Title, WeakReference Score, WeakReference Timeline, WeakReference Session)> all) =>
            all.SelectMany(o => new[] { ($"{o.Title}'s score", o.Score.Target), ($"{o.Title}'s timeline", o.Timeline.Target), ($"{o.Title}'s practice", o.Session.Target) })
                .Where(h => h.Item2 is not null);
        var written = 0;
        void Write(string? error)
        {
            if (Interlocked.Exchange(ref written, 1) != 0)
            {
                return;
            }

            List<Dictionary<string, object?>> done;
            lock (pieces)
            {
                done = [.. pieces];
            }

            var json = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["expected"] = expected,
                ["pieces"] = done,
                ["firstPieceMemoryMb"] = firstMb,
                ["lastPieceMemoryMb"] = lastMb,
                ["firstPieceManagedMb"] = firstManagedMb,
                ["lastPieceManagedMb"] = lastManagedMb,
                ["firstPieceAgainMemoryMb"] = againMb,
                ["firstPieceAgainManagedMb"] = againManagedMb,
                ["baselineMb"] = baselineMb,
                ["baselineCyclesMb"] = baselineCyclesMb.ToArray(),
                ["cyclesMb"] = cyclesMb.ToArray(),
                ["cyclesMedianMb"] = cyclesMedianMb,
                ["error"] = error,
            }, PerfJson);
            File.WriteAllText(path + ".tmp", json);
            File.Move(path + ".tmp", path, overwrite: true);
        }

        SoakStep("the library", "start", SoakStartMs);
        using var stop = new CancellationTokenSource();
        var watchdog = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                if (Stopwatch.GetTimestamp() > Interlocked.Read(ref _soakStepUntil))
                {
                    Write($"{Volatile.Read(ref _soakStep)} did not finish in time (a hang)");
                    return;
                }

                Thread.Sleep(100);
            }
        })
        { IsBackground = true, Name = "Soak watchdog" };
        watchdog.Start();
        string? failure = null;
        try
        {
            await PerfWait(() => Scores.Any() && _score is not null && !_selection.Loading, SoakStartMs);
            List<ScoreEntry> entries;
            if (Environment.GetEnvironmentVariable("PIANOCOACH_SOAK_CATALOG") is { Length: > 0 } catalog)
            {
                entries = [.. Directory.EnumerateFiles(catalog).Where(f => Path.GetExtension(f) is ".musicxml" or ".mxl" or ".xml").Order()
                    .Select(f => new ScoreEntry(Path.GetFileNameWithoutExtension(f), f, true,
                        Piece.Imported("soak:" + Path.GetFileName(f), Path.GetFileNameWithoutExtension(f), f)))];
                entries.ForEach(AddImported);
            }
            else
            {
                entries = [.. Scores];
            }

            expected = entries.Count;
            if (entries.Count > 0)
            {
                var largest = entries.MaxBy(e => File.Exists(e.Path) ? new FileInfo(e.Path).Length : 0)!;
                _soakEntries = entries;
                await SoakPieceAsync(entries[0]);
                await SoakPieceAsync(largest);
                await SoakPieceAsync(entries[0]);
                baselineMb = await ReopenMedianAsync(entries[0], baselineCyclesMb);
                _log.Info($"Soak baseline after warm-up (largest {largest.Title}): {baselineMb} MB private (median of 3)");
            }

            foreach (var entry in entries)
            {
                var piece = await SoakPieceAsync(entry);
                opened.Add((entry.Title, new WeakReference(_score), new WeakReference(_score?.Timeline), new WeakReference(_session)));
                piece["memoryMb"] = SoakMemoryMb();
                piece["managedMb"] = Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1);
                firstMb ??= (double)piece["memoryMb"]!;
                lastMb = (double)piece["memoryMb"]!;
                firstManagedMb ??= (double)piece["managedMb"]!;
                lastManagedMb = (double)piece["managedMb"]!;
                lock (pieces)
                {
                    pieces.Add(piece);
                }
                _log.Info($"Soak {piece["piece"]}: {JsonSerializer.Serialize(piece)}");
            }

            if (entries.Count > 0)
            {
                cyclesMedianMb = await ReopenMedianAsync(entries[0], cyclesMb);
                againMb = SoakMemoryMb();
                againManagedMb = Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1);
                var held = Held(opened).Where(h => !ReferenceEquals(h.Target, _score) && !ReferenceEquals(h.Target, _session)
                    && !ReferenceEquals(h.Target, _score?.Timeline)).Select(h => h.What).Distinct().ToList();
                _log.Info($"Soak {entries[0].Title} again: {againManagedMb} MB managed, {againMb} MB private, {held.Count} closed pieces held");
                if (cyclesMedianMb > baselineMb * 1.5)
                {
                    failure = $"private bytes with the first piece open again are {cyclesMedianMb} MB (median of 3), over 1.5× the {baselineMb} MB baseline after warm-up";
                }
                else if (held.Count > 0)
                {
                    failure = $"closed pieces are still held in memory: {string.Join(", ", held.Take(5))}";
                }
            }
        }
        catch (Exception ex)
        {
            failure = $"{Volatile.Read(ref _soakStep)}: {ex.GetType().Name}: {ex.Message}";
            _log.Error("Soak run", ex);
        }
        finally
        {
            stop.Cancel();
        }

        Write(failure);
        _log.Info($"Soak run written to {path}{(failure is null ? "" : $": {failure}")}");
    }

    private bool _soakDeviceLossTested;
    private List<ScoreEntry> _soakEntries = [];
    private readonly HashSet<ScoreEntry> _soakOpened = [];

    // A real reopen: opening the piece that is already open loads nothing, so another piece is opened first, the
    // smallest one that has opened before (else the smallest other one, which fails the run, named, if it is broken).
    private async Task SoakLeaveAsync(ScoreEntry entry)
    {
        static long Size(ScoreEntry e) => File.Exists(e.Path) ? new FileInfo(e.Path).Length : 0;
        var others = _soakEntries.Where(e => !Equals(e, entry)).ToList();
        if (!Equals(_selection.CurrentKey, entry) || others.Count == 0)
        {
            return;
        }

        var other = others.Where(_soakOpened.Contains).MinBy(Size) ?? others.MinBy(Size)!;
        SoakStep(Path.GetFileNameWithoutExtension(other.Path), "open between reopens", 60_000);
        Notice.IsOpen = false;
        OpenPractice(other);
        await PerfWait(() => !_selection.Loading && (Equals(_selection.CurrentKey, other) || Notice.IsOpen), 60_000);
        if (!Equals(_selection.CurrentKey, other))
        {
            throw new InvalidOperationException($"it did not open: {Notice.Title} {Notice.Message}".TrimEnd());
        }
    }

    private async Task<Dictionary<string, object?>> SoakPieceAsync(ScoreEntry entry)
    {
        var id = Path.GetFileNameWithoutExtension(entry.Path);
        await SoakLeaveAsync(entry);
        var started = Stopwatch.GetTimestamp();
        _soakSteps.Clear();

        SoakStep(id, "open");
        _log.Info($"Soak {id}: open");
        _perfDraws.Clear();
        var notice = Notice.IsOpen ? Notice.Message : null;
        Notice.IsOpen = false;
        OpenPractice(entry);
        await PerfWait(() => !_selection.Loading && (Equals(_selection.CurrentKey, entry) || Notice.IsOpen), SoakStepMs);
        if (!Equals(_selection.CurrentKey, entry))
        {
            throw new InvalidOperationException($"it did not open: {Notice.Title} {Notice.Message}".TrimEnd());
        }

        _soakOpened.Add(entry);
        await PerfDrawOf(_perfCommittedGeneration, "the first page", SoakStepMs);
        var score = _score!;

        // Pages: follow the first note of each later page, as practice and the demo do.
        var notes = score.Timeline.PlaybackNotes().SelectMany(n => n.NoteIds).ToList();
        for (var page = 1; page < score.Pages.Count; page++)
        {
            if (notes.FirstOrDefault(n => score.PageOf(n) == page) is not { } note)
            {
                continue;
            }

            SoakStep(id, $"page {page + 1} of {score.Pages.Count}");
            var before = Score.Generation;
            Score.Follow(note);
            await PerfDrawOf(PerfChanged(before, $"turning to page {page + 1}"), $"page {page + 1}", SoakStepMs);
        }
        Score.Follow(null);

        // Zoom in one step and back, each to its new layout drawn.
        foreach (var percent in new[] { ScoreZoom.In(Score.ZoomPercent), Score.ZoomPercent })
        {
            SoakStep(id, $"zoom to {percent}%");
            var layouts = _perfLayouts.Count;
            var before = Score.Generation;
            Score.SetZoom(percent);
            await PerfDrawOf(PerfChanged(before, $"zoom to {percent}%"), $"zoom to {percent}%", SoakStepMs);
            SoakStep(id, $"zoom to {percent}%: the new layout");
            await PerfWait(() => _perfLayouts.Count > layouts, SoakStepMs);
            SoakStep(id, $"zoom to {percent}%: the new layout drawn");
            await PerfDrawOf(_perfLayouts[layouts].Generation, $"the {percent}% layout", SoakStepMs);
        }

        // One wait-mode pass on the fake piano: each expected note played until the practice moves on.
        SoakStep(id, "pass");
        var s = _session ?? throw new InvalidOperationException("no practice to play");
        var played = 0;
        while (!s.Finished)
        {
            var index = s.CurrentIndex;
            var ev = s.CurrentEvent;
            var pitches = ev.GraceNotes.Concat(ev.Pitches).ToList();

            // Grace notes are played first and only once: grading ignores them, so they never count as matched.
            foreach (var grace in ev.GraceNotes)
            {
                OnPlayed(grace, Now);
                played++;
            }

            for (var tries = 0; !s.Finished && s.CurrentIndex == index; tries++)
            {
                var next = ev.Pitches.Where(p => !s.MatchedPitches.Contains(p)).Select(p => (int?)p).FirstOrDefault();
                if (next is not { } pitch || tries > pitches.Count)
                {
                    throw new InvalidOperationException($"the pass is stuck at event {index + 1} ({string.Join(" ", pitches)})");
                }

                OnPlayed(pitch, Now);
                played++;
            }

            if (s.Finished || s.CurrentIndex < index)
            {
                break;
            }

            if (played % 20 == 0)
            {
                SoakStep(id, $"pass, event {s.CurrentIndex + 1}");
                await Task.Delay(1);
            }
        }

        // Once a run: the graphics device lost while the coloured notes are restored onto newly parsed pages must abort
        // that drawing pass and draw again, not crash (ST-3W review: a locked desktop lost the device mid-soak).
        if (!_soakDeviceLossTested && Score.ColourCount > 0)
        {
            _soakDeviceLossTested = true;
            SoakStep(id, "device lost while restoring colours");
            var lost = Score.Generation + 1;
            Score.SimulateDeviceLossOnRestore();
            await PerfWait(() => Score.Generation > lost, SoakStepMs);
            await PerfDrawOf(Score.Generation, "the redraw after a lost device", SoakStepMs);
            if (_perfDraws.Any(d => d.Generation == lost))
            {
                throw new InvalidOperationException("the drawing pass aborted by the lost device was reported as drawn");
            }
            _log.Info($"Soak {id}: device lost while restoring {Score.ColourCount} colours, drawn again");
        }

        SoakStep(id, "close");
        ShowScreen(Screen.Library);
        await Task.Delay(100);
        if (Notice.IsOpen && Notice.Severity == Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error && Notice.Message != notice)
        {
            throw new InvalidOperationException($"an error was shown: {Notice.Title} {Notice.Message}");
        }

        _soakSteps.Add(("end", Stopwatch.GetTimestamp()));
        var slowest = _soakSteps.Zip(_soakSteps.Skip(1), (a, b) => (a.Step, Ms: Ms(a.At, b.At))).MaxBy(x => x.Ms);
        return new()
        {
            ["piece"] = id,
            ["slowestStep"] = $"{slowest.Step} {slowest.Ms} ms",
            ["pages"] = score.Pages.Count,
            ["notesPlayed"] = played,
            ["ms"] = Ms(started, Stopwatch.GetTimestamp()),
        };
    }
}
