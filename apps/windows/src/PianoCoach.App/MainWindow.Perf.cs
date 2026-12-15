using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using PianoCoach.Input;
using PianoCoach.Playback;
using PianoCoach.Score;

namespace PianoCoach.App;

/// <summary>
/// Test mode only (fake piano): PIANOCOACH_PERF_RUN=&lt;json path&gt; times the app's own paths on a fixed corpus and writes
/// the numbers there (tests/ui/PerfE2E.ps1). Each score is opened, its pages followed, zoomed in and back, its demo
/// started and notes played into the practice, through the same methods the buttons and the piano use. A watchdog
/// thread posts to the UI thread every 10 ms; the longest wait for such a post is the longest the UI thread was blocked.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly string[] PerfCorpus = ["twinkle", "debussy-clair-de-lune", "chopin-nocturne-op9-no2", "beethoven-moonlight-3"];

    private static readonly JsonSerializerOptions PerfJson = new() { WriteIndented = true };

    private double _perfLoadMs;
    private long _perfCommittedAt;
    private readonly List<ScoreDrawn> _perfDraws = [];
    private readonly List<(long Started, long At)> _perfLayouts = [];
    private long _perfMaxLag;

    private static string? PerfRunPath =>
        MidiInputService.FakePianoEnabled && Environment.GetEnvironmentVariable("PIANOCOACH_PERF_RUN") is { Length: > 0 } path ? path : null;

    private void StartPerfRun()
    {
        if (PerfRunPath is not { } path)
        {
            return;
        }

        EventHandler<object>? first = null;
        first = (_, _) =>
        {
            CompositionTarget.Rendering -= first;
            var coldMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            _ = PerfRunAsync(path, coldMs);
        };
        CompositionTarget.Rendering += first;
    }

    private static double Ms(long from, long to) => Math.Round((to - from) * 1000.0 / Stopwatch.Frequency, 1);

    private async Task PerfRunAsync(string path, double coldMs)
    {
        Score.Drawn += d => _perfDraws.Add(d);
        Score.LaidOut += started => _perfLayouts.Add((started, Stopwatch.GetTimestamp()));
        using var stop = new CancellationTokenSource();
        var queue = DispatcherQueue;
        var watchdog = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                var posted = Stopwatch.GetTimestamp();
                queue.TryEnqueue(() =>
                {
                    var lag = Stopwatch.GetTimestamp() - posted;
                    if (lag > _perfMaxLag)
                    {
                        _perfMaxLag = lag;
                    }
                });
                Thread.Sleep(10);
            }
        })
        { IsBackground = true, Name = "Perf watchdog" };
        watchdog.Start();
        var results = new List<Dictionary<string, object?>>();
        string? error = null;
        try
        {
            await PerfWait(() => Scores.Any() && _score is not null && !_selection.Loading, 120_000);
            var corpus = PerfCorpus.Select(n => Scores.FirstOrDefault(s => Path.GetFileNameWithoutExtension(s.Path) == n)).OfType<ScoreEntry>().ToList();
            if (corpus.Count > 0 && corpus.Any(e => Equals(e, _selection.CurrentKey)))
            {
                // Start from a score outside the corpus, so every corpus score really loads.
                var other = Scores.First(s => !corpus.Contains(s));
                OpenPractice(other);
                await PerfWait(() => Equals(_selection.CurrentKey, other) && !_selection.Loading, 60_000);
            }

            foreach (var entry in corpus)
            {
                results.Add(await PerfScoreAsync(entry));
            }
        }
        catch (Exception ex)
        {
            error = ex.ToString();
            _log.Error("Perf run", ex);
        }
        finally
        {
            stop.Cancel();
        }

        using var process = Process.GetCurrentProcess();
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["coldStartMs"] = Math.Round(coldMs),
            ["peakWorkingSetMb"] = Math.Round(process.PeakWorkingSet64 / 1048576.0),
            ["scores"] = results,
            ["error"] = error,
        }, PerfJson);
        await File.WriteAllTextAsync(path + ".tmp", json);
        File.Move(path + ".tmp", path, overwrite: true);
        _log.Info($"Perf run written to {path}");
    }

    private static async Task PerfWait(Func<bool> done, int timeoutMs)
    {
        var until = Stopwatch.GetTimestamp() + (timeoutMs * Stopwatch.Frequency / 1000);
        while (!done())
        {
            if (Stopwatch.GetTimestamp() > until)
            {
                throw new TimeoutException("Perf run: timed out");
            }

            await Task.Delay(5);
        }
    }

    // The first drawing pass that ended after the timestamp, waiting for it up to timeoutMs (null if none).
    private async Task<ScoreDrawn?> PerfDrawAfter(long after, int timeoutMs = 10_000)
    {
        try
        {
            await PerfWait(() => _perfDraws.Any(d => d.At > after), timeoutMs);
        }
        catch (TimeoutException)
        {
            return null;
        }

        return _perfDraws.First(d => d.At > after);
    }

    private double PerfLag()
    {
        var lag = Math.Round(_perfMaxLag * 1000.0 / Stopwatch.Frequency, 1);
        _perfMaxLag = 0;
        return lag;
    }

    private async Task<Dictionary<string, object?>> PerfScoreAsync(ScoreEntry entry)
    {
        var r = new Dictionary<string, object?> { ["score"] = Path.GetFileNameWithoutExtension(entry.Path) };
        await Task.Delay(500);

        // Open: selecting the piece to its first drawn page.
        _perfDraws.Clear();
        PerfLag();
        var t0 = Stopwatch.GetTimestamp();
        OpenPractice(entry);
        await PerfWait(() => Equals(_selection.CurrentKey, entry) && !_selection.Loading, 60_000);
        var committed = _perfCommittedAt;
        var first = await PerfDrawAfter(committed) ?? throw new TimeoutException("Perf run: no first page");
        r["openMs"] = Ms(t0, first.At);
        r["verovioLoadMs"] = Math.Round(_perfLoadMs, 1);
        r["commitMs"] = Ms(t0, committed);
        r["firstDrawMs"] = Math.Round(first.DrawMs, 1);
        r["svgDocumentsMs"] = Math.Round(first.DocumentsMs, 1);
        r["pages"] = Score.PageCount;
        r["notes"] = _score!.Timeline.PlaybackNotes().Count;
        await Task.Delay(300);
        r["openUiBlockMs"] = PerfLag();
        r["workingSetMb"] = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576.0);

        // Page turn: follow the first note of each later page (as practice and the demo do).
        var turns = new List<double>();
        var notes = _score.Timeline.PlaybackNotes().SelectMany(n => n.NoteIds).ToList();
        for (var page = 1; page < Math.Min(_score.Pages.Count, 4); page++)
        {
            if (notes.FirstOrDefault(id => _score.PageOf(id) == page) is not { } id)
            {
                continue;
            }

            var t = Stopwatch.GetTimestamp();
            Score.Follow(id);
            if (await PerfDrawAfter(t, 2000) is { } d)
            {
                turns.Add(Ms(t, d.At));
            }

            await Task.Delay(400);
        }
        Score.Follow(null);
        r["pageTurnMs"] = turns.Count > 0 ? turns.Max() : null;
        r["pageTurnUiBlockMs"] = PerfLag();

        // Zoom in one step and back: the first (scaled) frame, then Verovio's new layout until it is drawn.
        double zoomFirst = 0, relayout = 0, zoomTotal = 0;
        foreach (var percent in new[] { ScoreZoom.In(Score.ZoomPercent), Score.ZoomPercent })
        {
            var t = Stopwatch.GetTimestamp();
            var layouts = _perfLayouts.Count;
            Score.SetZoom(percent);
            if (await PerfDrawAfter(t, 2000) is { } d)
            {
                zoomFirst = Math.Max(zoomFirst, Ms(t, d.At));
            }

            await PerfWait(() => _perfLayouts.Count > layouts, 30_000);
            var layout = _perfLayouts[layouts];
            if (await PerfDrawAfter(layout.At, 2000) is { } laid)
            {
                relayout = Math.Max(relayout, Ms(layout.Started, laid.At));
                zoomTotal = Math.Max(zoomTotal, Ms(t, laid.At));
            }

            await Task.Delay(300);
        }
        r["zoomFirstFrameMs"] = zoomFirst;
        r["zoomRelayoutMs"] = relayout;
        r["zoomTotalMs"] = zoomTotal;
        r["zoomUiBlockMs"] = PerfLag();

        // Demo: Listen to the first highlighted note drawn.
        long noteOn = 0;
        void OnAction(DemoAction a)
        {
            if (a.Kind == DemoActionKind.NoteOn && noteOn == 0)
            {
                noteOn = Stopwatch.GetTimestamp();
            }
        }
        _demo.ActionPlayed += OnAction;
        var demoAt = Stopwatch.GetTimestamp();
        OnDemo(DemoListen, new RoutedEventArgs());
        await PerfWait(() => noteOn != 0, 10_000);
        _demo.ActionPlayed -= OnAction;
        r["demoFirstNoteMs"] = Ms(demoAt, noteOn);
        r["demoStartMs"] = await PerfDrawAfter(noteOn, 2000) is { } shown ? Ms(demoAt, shown.At) : null;
        await Task.Delay(300);
        _demo.Stop();
        await PerfWait(() => !_demo.Active && _session is { Finished: false }, 10_000);
        r["demoUiBlockMs"] = PerfLag();

        // Note in → feedback drawn: a note arrives off the UI thread like a piano's and is handled through the inbox.
        var feedback = new List<double>();
        var handle = new List<double>();
        for (var i = 0; i < 20 && _session is { Finished: false } s; i++)
        {
            var ev = s.CurrentEvent;
            var pitch = ev.GraceNotes.Concat(ev.Pitches).FirstOrDefault(p => !s.MatchedPitches.Contains(p), 60);
            var t = Stopwatch.GetTimestamp();
            long handled = 0;
            await Task.Run(() =>
            {
                _played.Add(new QueuedInput(-1, null, pitch));
                OnUi("Perf note", () =>
                {
                    var h = Stopwatch.GetTimestamp();
                    Advance();
                    handled = Stopwatch.GetTimestamp() - h;
                });
            });
            if (await PerfDrawAfter(t, 1000) is { } d)
            {
                feedback.Add(Ms(t, d.At));
            }

            handle.Add(Math.Round(handled * 1000.0 / Stopwatch.Frequency, 2));
            await Task.Delay(50);
        }
        feedback.Sort();
        r["noteFeedbackMedianMs"] = feedback.Count > 0 ? feedback[feedback.Count / 2] : null;
        r["noteFeedbackMaxMs"] = feedback.Count > 0 ? feedback[^1] : null;
        r["noteHandleMaxMs"] = handle.Count > 0 ? handle.Max() : null;
        r["noteUiBlockMs"] = PerfLag();
        _log.Info($"Perf {r["score"]}: {JsonSerializer.Serialize(r)}");
        return r;
    }
}
