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
/// <para>Each time is to the first drawing pass that drew the content change being timed (<see cref="ScoreView.Generation"/>),
/// not just any later pass. A missing score, change or drawing pass fails the run rather than leaving a gap.</para>
/// </summary>
public sealed partial class MainWindow
{
    private static readonly string[] PerfCorpus = ["twinkle", "debussy-clair-de-lune", "chopin-nocturne-op9-no2", "beethoven-moonlight-3"];

    private static readonly JsonSerializerOptions PerfJson = new() { WriteIndented = true };

    private double _perfOpenCallMs;
    private long _perfMaxLagAt;
    private double _perfLoadMs;
    private int _perfLoadWidth;
    private long _perfCommittedAt;
    private long _perfCommitDoneAt;
    private long _perfLoadDoneAt;
    private long _perfSettledAt;
    private long _perfCommittedGeneration;
    private long _perfEarlyGeneration = -1;
    private readonly List<ScoreDrawn> _perfDraws = [];
    private readonly List<(long At, long Generation)> _perfKeyDraws = [];
    private readonly List<(long Started, long At, long Generation)> _perfLayouts = [];
    private readonly List<string> _perfLayoutCauses = [];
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

    // The middle sample (the upper one of an even count); null, not 0, when there is none.
    private static double? Median(List<double> samples) => samples.Count == 0 ? null : samples.Order().ElementAt(samples.Count / 2);

    private async Task PerfRunAsync(string path, double coldMs)
    {
        Score.Drawn += d => _perfDraws.Add(d);
        Keyboard.Drawn += (at, generation) => _perfKeyDraws.Add((at, generation));
        Score.LaidOut += started =>
        {
            _perfLayouts.Add((started, Stopwatch.GetTimestamp(), Score.Generation));
            _perfLayoutCauses.Add($"{Score.LastLayoutCause}, generation {Score.Generation} (committed {_perfCommittedGeneration})");
        };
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
                        _perfMaxLagAt = posted;
                    }
                });
                Thread.Sleep(10);
            }
        })
        { IsBackground = true, Name = "Perf watchdog" };
        watchdog.Start();
        var results = new List<Dictionary<string, object?>>();
        Dictionary<string, object?>? fresh = null;
        string? error = null;
        try
        {
            await PerfWait(() => Scores.Any() && _score is not null && !_selection.Loading, 120_000);
            var corpus = PerfCorpus.Select(n => Scores.FirstOrDefault(s => Path.GetFileNameWithoutExtension(s.Path) == n)
                ?? throw new InvalidOperationException($"Perf run: corpus score {n} is missing")).ToList();
            // Start from a score outside the corpus, so every corpus score really loads.
            var other = Scores.First(s => !corpus.Contains(s));
            fresh = await PerfFreshImportAsync(corpus[^1]);
            if (corpus.Any(e => Equals(e, _selection.CurrentKey)))
            {
                OpenPractice(other);
                await PerfWait(() => Equals(_selection.CurrentKey, other) && !_selection.Loading, 60_000);
            }

            foreach (var entry in corpus)
            {
                results.Add(await PerfScoreAsync(entry));
            }

            // Opened again (from another score): its layout is kept now.
            for (var i = 0; i < corpus.Count; i++)
            {
                OpenPractice(other);
                await PerfWait(() => Equals(_selection.CurrentKey, other) && !_selection.Loading, 60_000);
                await Task.Delay(500);
                var (t0, first) = await PerfOpenAsync(corpus[i]);
                results[i]["reopenMs"] = Ms(t0, first.At);
                foreach (var (k, v) in PerfOpenStages("reopen", t0, first))
                {
                    results[i][k] = v;
                }
                results[i]["reopenUiBlockMs"] = PerfLag();
            }

            // Imported: each corpus score added as the import does (checked, then stored), then opened from another score
            // for the first time. The layouts kept so far go first, so its check lays it out afresh.
            await Task.Run(() => Array.ForEach(Directory.GetFiles(Path.Combine(DataDir, "Layouts"), "*.layout"), File.Delete));
            for (var i = 0; i < corpus.Count; i++)
            {
                var source = corpus[i].Path;
                var text = await Task.Run(() => ScoreImport.MusicXml(File.ReadAllBytes(source)));
                var checking = Stopwatch.GetTimestamp();
                await NewScoreLoad(_loader!)(text);
                results[i]["importCheckMs"] = Ms(checking, Stopwatch.GetTimestamp());
                var stored = await Task.Run(() => ScoreImport.Store(ImportedScoresDir, Path.GetFileName(source), text));
                var imported = ScoreEntry.Import(stored, null, await Task.Run(() => ScoreFacts.Read(text)));
                AddImported(imported);
                OpenPractice(other);
                await PerfWait(() => Equals(_selection.CurrentKey, other) && !_selection.Loading, 60_000);
                await Task.Delay(500);
                var (t0, first) = await PerfOpenAsync(imported);
                results[i]["importedOpenMs"] = Ms(t0, first.At);
                results[i]["importedOpenUiBlockMs"] = PerfLag();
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
            ["freshImport"] = fresh,
            ["scores"] = results,
            ["error"] = error,
        }, PerfJson);
        await File.WriteAllTextAsync(path + ".tmp", json);
        File.Move(path + ".tmp", path, overwrite: true);
        _log.Info($"Perf run written to {path}");
    }

    // A fresh launch's import from the library, then its first open: the practice page has never been laid out, so the
    // check must lay the score out at the width the open will draw it at (not the collapsed view's), and the open must
    // find that layout kept (no layout written) and draw it without laying it out again.
    private async Task<Dictionary<string, object?>> PerfFreshImportAsync(ScoreEntry source)
    {
        ShowScreen(Screen.Library);
        await Task.Delay(500);
        if (PracticePage.ActualWidth > 1)
        {
            throw new InvalidOperationException("Perf run: the practice page was laid out before the fresh-launch import");
        }

        var layouts = Path.Combine(DataDir, "Layouts");
        int Kept() => Directory.Exists(layouts) ? Directory.GetFiles(layouts, "*.layout").Length : 0;
        void Forget()
        {
            if (Directory.Exists(layouts))
            {
                Array.ForEach(Directory.GetFiles(layouts, "*.layout"), File.Delete);
            }
        }

        var r = new Dictionary<string, object?> { ["score"] = Path.GetFileNameWithoutExtension(source.Path) };
        await Task.Run(Forget);
        var text = await Task.Run(() => ScoreImport.MusicXml(File.ReadAllBytes(source.Path)));
        var checkWidth = Score.WantedPageWidth;
        var checking = Stopwatch.GetTimestamp();
        await NewScoreLoad(_loader!)(text);
        r["checkMs"] = Ms(checking, Stopwatch.GetTimestamp());
        var stored = await Task.Run(() => ScoreImport.Store(ImportedScoresDir, "fresh-" + Path.GetFileName(source.Path), text));
        var imported = ScoreEntry.Import(stored, null, await Task.Run(() => ScoreFacts.Read(text)));
        AddImported(imported);
        var kept = await Task.Run(Kept);
        var layoutsBefore = _perfLayouts.Count;
        var previewsBefore = DetailPreview.Layouts;
        var (t0, first) = await PerfOpenAsync(imported);
        r["openMs"] = Ms(t0, first.At);
        r["layoutsWrittenAtFirstPage"] = await Task.Run(Kept) - kept;
        r["verovioLoadMs"] = Math.Round(_perfLoadMs, 1);
        // Where the first open's UI block goes: the synchronous open call (the practice page shown for the first time) and the
        // first drawing pass (SVG documents, drawing, surface).
        r["openCallMs"] = _perfOpenCallMs;
        r["commitCallMs"] = Ms(_perfCommittedAt, _perfCommitDoneAt);
        // UI-thread checkpoints from the open, to place the longest block (openUiBlockAtMs + openUiBlockMs) among them.
        r["loadDoneAtMs"] = Ms(t0, _perfLoadDoneAt);
        r["committedAtMs"] = Ms(t0, _perfCommittedAt);
        r["commitDoneAtMs"] = Ms(t0, _perfCommitDoneAt);
        r["settledAtMs"] = Ms(t0, _perfSettledAt);
        r["drawStartAtMs"] = Math.Round(Ms(t0, first.At) - first.DrawMs, 1);
        r["firstDrawMs"] = Math.Round(first.DrawMs, 1);
        r["svgDocumentsMs"] = Math.Round(first.DocumentsMs, 1);
        r["firstSurfaceMs"] = Math.Round(first.SurfaceMs, 1);
        // Long enough for a re-layout the view's real width would ask for (250 ms debounce, then Verovio).
        await Task.Delay(3000);
        r["openUiBlockAtMs"] = Ms(t0, _perfMaxLagAt); // when the longest block began, from the open
        r["openUiBlockMs"] = PerfLag();
        r["checkPageWidth"] = checkWidth;
        r["openLoadPageWidth"] = _perfLoadWidth;
        r["openPageWidth"] = Score.WantedPageWidth;
        r["layoutsWritten"] = await Task.Run(Kept) - kept;
        r["relayouts"] = _perfLayouts.Count - layoutsBefore;
        r["relayoutCauses"] = _perfLayoutCauses.Skip(layoutsBefore).ToList();
        r["previewLayouts"] = DetailPreview.Layouts - previewsBefore;
        // The corpus' own opens below start cold.
        await Task.Run(Forget);
        return r;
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

    // The first drawing pass that drew the score at content generation `generation` (or later), never an early page
    // (ScoreDraws.Final); none within timeoutMs fails the run.
    private async Task<ScoreDrawn> PerfDrawOf(long generation, string what, int timeoutMs = 10_000)
    {
        try
        {
            await PerfWait(() => ScoreDraws.Final(_perfDraws, generation) is not null, timeoutMs);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"Perf run: {what} was never drawn");
        }

        return ScoreDraws.Final(_perfDraws, generation)!.Value;
    }

    // The end of the first keyboard drawing pass that drew key generation `generation` (or later).
    private async Task<long> PerfKeysDrawOf(long generation, string what, int timeoutMs)
    {
        try
        {
            await PerfWait(() => _perfKeyDraws.Any(d => d.Generation >= generation), timeoutMs);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"Perf run: {what} were never drawn");
        }

        return _perfKeyDraws.First(d => d.Generation >= generation).At;
    }

    // The score's content generation after a change made since `before`; no change fails the run.
    private long PerfChanged(long before, string what) =>
        Score.Generation > before ? Score.Generation : throw new InvalidOperationException($"Perf run: {what} changed nothing on screen");

    private double PerfLag()
    {
        var lag = Math.Round(_perfMaxLag * 1000.0 / Stopwatch.Frequency, 1);
        _perfMaxLag = 0;
        return lag;
    }

    // Selects the piece and waits for its first drawn page: when it was asked for and that drawing pass.
    private async Task<(long Asked, ScoreDrawn First)> PerfOpenAsync(ScoreEntry entry)
    {
        _perfDraws.Clear();
        _perfEarlyGeneration = -1;
        PerfLag();
        var t0 = Stopwatch.GetTimestamp();
        OpenPractice(entry);
        _perfOpenCallMs = Ms(t0, Stopwatch.GetTimestamp());
        await PerfWait(() => Equals(_selection.CurrentKey, entry) && !_selection.Loading, 180_000);
        if (_perfCommittedAt < t0)
        {
            throw new InvalidOperationException($"Perf run: {Path.GetFileNameWithoutExtension(entry.Path)} was not committed");
        }

        return (t0, await PerfDrawOf(_perfCommittedGeneration, "the first page"));
    }

    // How an open was drawn: the score's own first draw and, when Verovio laid it out, the early first page before it.
    private Dictionary<string, object?> PerfOpenStages(string prefix, long t0, ScoreDrawn first)
    {
        var early = ScoreDraws.EarlyPage(_perfDraws, _perfEarlyGeneration);
        return new()
        {
            [$"{prefix}FirstPageMs"] = Ms(t0, (early ?? first).At),
            [$"{prefix}EarlyPage"] = early is not null,
            [$"{prefix}EarlyGeneration"] = _perfEarlyGeneration,
            [$"{prefix}CommittedGeneration"] = _perfCommittedGeneration,
            [$"{prefix}DrawGeneration"] = first.Generation,
            [$"{prefix}DrawEarly"] = first.Early,
        };
    }

    private async Task<Dictionary<string, object?>> PerfScoreAsync(ScoreEntry entry)
    {
        var r = new Dictionary<string, object?> { ["score"] = Path.GetFileNameWithoutExtension(entry.Path) };
        await Task.Delay(500);

        // Open: selecting the piece to its first drawn page.
        var (t0, first) = await PerfOpenAsync(entry);
        var committed = _perfCommittedAt;
        r["openMs"] = Ms(t0, first.At);
        foreach (var (k, v) in PerfOpenStages("open", t0, first))
        {
            r[k] = v;
        }
        r["verovioLoadMs"] = Math.Round(_perfLoadMs, 1);
        r["commitMs"] = Ms(t0, committed);
        r["commitCallMs"] = Ms(committed, _perfCommitDoneAt);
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
            var id = notes.FirstOrDefault(id => _score.PageOf(id) == page)
                ?? throw new InvalidOperationException($"Perf run: no note on page {page + 1}");
            var t = Stopwatch.GetTimestamp();
            var before = Score.Generation;
            Score.Follow(id);
            var d = await PerfDrawOf(PerfChanged(before, $"turning to page {page + 1}"), $"page {page + 1}", 2000);
            turns.Add(Ms(t, d.At));
            await Task.Delay(400);
        }
        Score.Follow(null);
        // One page has no page turn; every other score must have timed one.
        r["pageTurnMs"] = turns.Count > 0 ? turns.Max() : _score.Pages.Count > 1 ? throw new InvalidOperationException("Perf run: no page turn") : null;
        r["pageTurnUiBlockMs"] = PerfLag();

        // Zoom in one step and back: the first (scaled) frame, then Verovio's new layout until it is drawn.
        double zoomFirst = 0, relayout = 0, zoomTotal = 0, zoomDrawMax = 0, zoomDocumentsMax = 0, zoomBlock = 0;
        string? zoomBlockStage = null;
        PerfLag();
        foreach (var percent in new[] { ScoreZoom.In(Score.ZoomPercent), Score.ZoomPercent })
        {
            var t = Stopwatch.GetTimestamp();
            var draws = _perfDraws.Count;
            var layouts = _perfLayouts.Count;
            var before = Score.Generation;
            Score.SetZoom(percent);
            var d = await PerfDrawOf(PerfChanged(before, $"zoom to {percent}%"), $"zoom to {percent}%", 2000);
            zoomFirst = Math.Max(zoomFirst, Ms(t, d.At));
            await PerfWait(() => _perfLayouts.Count > layouts, 30_000);
            var layout = _perfLayouts[layouts];
            var laid = await PerfDrawOf(layout.Generation, $"the {percent}% layout", 2000);
            relayout = Math.Max(relayout, Ms(layout.Started, laid.At));
            zoomTotal = Math.Max(zoomTotal, Ms(t, laid.At));

            await Task.Delay(300);
            // Which stage blocked the UI thread longest: the scaled first frame, waiting for Verovio, or the new layout.
            foreach (var drawn in _perfDraws.Skip(draws))
            {
                zoomDrawMax = Math.Max(zoomDrawMax, drawn.DrawMs);
                zoomDocumentsMax = Math.Max(zoomDocumentsMax, drawn.DocumentsMs);
            }
            var block = Math.Round(_perfMaxLag * 1000.0 / Stopwatch.Frequency, 1);
            if (block > zoomBlock)
            {
                zoomBlock = block;
                zoomBlockStage = _perfMaxLagAt < d.At ? "first frame" : _perfMaxLagAt < layout.At ? "re-layout" : "new layout drawn";
            }
        }
        r["zoomDrawMaxMs"] = zoomDrawMax;
        r["zoomDocumentsMaxMs"] = zoomDocumentsMax;
        r["zoomUiBlockStage"] = zoomBlockStage;
        r["zoomFirstFrameMs"] = zoomFirst;
        r["zoomRelayoutMs"] = relayout;
        r["zoomTotalMs"] = zoomTotal;
        r["zoomUiBlockMs"] = PerfLag();

        // Demo: Listen to the first highlighted note drawn.
        long noteOn = 0, highlighted = 0;
        void OnAction(DemoAction a)
        {
            // Raised on the UI thread after the window's own handler has highlighted the note.
            if (a.Kind == DemoActionKind.NoteOn && noteOn == 0)
            {
                noteOn = Stopwatch.GetTimestamp();
                highlighted = Score.Generation;
            }
        }
        _demo.ActionPlayed += OnAction;
        var demoAt = Stopwatch.GetTimestamp();
        OnDemo(DemoListen, new RoutedEventArgs());
        await PerfWait(() => noteOn != 0, 10_000);
        _demo.ActionPlayed -= OnAction;
        r["demoFirstNoteMs"] = Ms(demoAt, noteOn);
        r["demoStartMs"] = Ms(demoAt, (await PerfDrawOf(highlighted, "the demo's first note", 2000)).At);
        await Task.Delay(300);
        _demo.Stop();
        await PerfWait(() => !_demo.Active && _session is { Finished: false }, 10_000);
        r["demoUiBlockMs"] = PerfLag();

        // Note in → feedback drawn: a note arrives off the UI thread like a piano's and is handled through the inbox.
        // Notes that recolour the score and notes that change only the keys are reported apart (the score is the slow one).
        var feedback = new List<double>();
        var scoreFeedback = new List<double>();
        var keysFeedback = new List<double>();
        var scoreDraw = new List<double>();
        var scoreSurface = new List<double>();
        var handle = new List<double>();
        const int PerfNotes = 20;
        for (var i = 0; i < PerfNotes; i++)
        {
            var s = _session is { Finished: false } open ? open : throw new InvalidOperationException($"Perf run: practice ended after {i} notes");
            var index = s.CurrentIndex;
            var ev = s.CurrentEvent;
            var pitch = ev.GraceNotes.Concat(ev.Pitches).FirstOrDefault(p => !s.MatchedPitches.Contains(p), 60);
            var t = Stopwatch.GetTimestamp();
            long handled = 0, shown = 0, keysShown = 0;
            await Task.Run(() =>
            {
                _played.Add(new QueuedInput(-1, null, pitch));
                OnUi("Perf note", () =>
                {
                    var before = Score.Generation;
                    var keysBefore = Keyboard.Generation;
                    var h = Stopwatch.GetTimestamp();
                    Advance();
                    handled = Stopwatch.GetTimestamp() - h;
                    // This note was handled here (not by an earlier drain) only if practice moved on or matched it.
                    var took = s.Finished || s.CurrentIndex != index || s.MatchedPitches.Contains(pitch);
                    keysShown = took && Keyboard.Generation > keysBefore ? Keyboard.Generation : -1;
                    shown = took && Score.Generation > before ? Score.Generation : -1;
                });
            });
            await PerfWait(() => shown != 0, 2000);
            if (shown < 0 && keysShown < 0)
            {
                throw new InvalidOperationException($"Perf run: note {i + 1} ({pitch}) was not handled with an on-screen change");
            }

            // Feedback is drawn once every surface it changed (the score, the keys or both) has drawn that change.
            var drawn = new List<long>();
            if (shown > 0)
            {
                var pass = await PerfDrawOf(shown, $"note {i + 1}'s feedback", 1000);
                drawn.Add(pass.At);
                scoreDraw.Add(Math.Round(pass.DrawMs, 1));
                scoreSurface.Add(Math.Round(pass.SurfaceMs, 1));
            }

            if (keysShown > 0)
            {
                drawn.Add(await PerfKeysDrawOf(keysShown, $"note {i + 1}'s keys", 1000));
            }

            var ms = Ms(t, drawn.Max());
            feedback.Add(ms);
            (shown > 0 ? scoreFeedback : keysFeedback).Add(ms);
            handle.Add(Math.Round(handled * 1000.0 / Stopwatch.Frequency, 2));
            await Task.Delay(50);
        }
        r["noteFeedbackMedianMs"] = Median(feedback);
        r["noteFeedbackMaxMs"] = feedback.Max();
        // No such note: null (missing), never 0.
        r["noteScoreFeedbackMedianMs"] = Median(scoreFeedback);
        r["noteScoreFeedbackMaxMs"] = scoreFeedback.Count > 0 ? scoreFeedback.Max() : null;
        r["noteKeysFeedbackMedianMs"] = Median(keysFeedback);
        r["noteKeysFeedbackMaxMs"] = keysFeedback.Count > 0 ? keysFeedback.Max() : null;
        r["noteScoreDrawMaxMs"] = scoreDraw.Count > 0 ? scoreDraw.Max() : null;
        r["noteScoreSurfaceMaxMs"] = scoreSurface.Count > 0 ? scoreSurface.Max() : null;
        r["noteHandleMaxMs"] = handle.Max();
        r["noteScoreChanges"] = scoreFeedback.Count;
        r["noteUiBlockMs"] = PerfLag();
        _log.Info($"Perf {r["score"]}: {JsonSerializer.Serialize(r)}");
        return r;
    }
}
