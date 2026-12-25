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
/// even of the UI thread itself) writes the run as failed, naming the piece and the step. The managed heap after a full
/// collection must stay within 1.5× of that after the first piece, or 5 MB above it when that is more, as a few MB is
/// noise (the leak check); private bytes, which also grow while
/// native font and drawing caches warm up on new content and then level off, must stay within 2×.</para>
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
        double? firstMb = null, lastMb = null, firstManagedMb = null, lastManagedMb = null;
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
            foreach (var entry in entries)
            {
                var piece = await SoakPieceAsync(entry);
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

            if (lastManagedMb > Math.Max(firstManagedMb.GetValueOrDefault() * 1.5, firstManagedMb.GetValueOrDefault() + 5))
            {
                failure = $"the managed heap after the last piece is {lastManagedMb} MB, over 1.5× (and 5 MB above) the {firstManagedMb} MB after the first";
            }
            else if (lastMb > firstMb * 2)
            {
                failure = $"memory after the last piece is {lastMb} MB, over 2× the {firstMb} MB after the first";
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

    private async Task<Dictionary<string, object?>> SoakPieceAsync(ScoreEntry entry)
    {
        var id = Path.GetFileNameWithoutExtension(entry.Path);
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
