namespace PianoCoach.Score;

public enum SelectOutcome
{
    /// <summary>The new item was loaded and is now <see cref="ScoreSelection{T}.Current"/>; the caller commits it.</summary>
    Loaded,

    /// <summary>The current item was selected again; any pending load was dropped and nothing changes.</summary>
    Unchanged,

    /// <summary>A newer selection, or closing, overtook this load; its result (or error) is discarded.</summary>
    Stale,
}

/// <summary>
/// The score a window is practising and the one it is switching to. Only the latest selection may take effect; while it
/// loads, <see cref="Loading"/> is true so the caller can hold input and settings, and the current score and its practice
/// stay as they were. A failed load leaves <see cref="Current"/> and <see cref="CurrentKey"/> untouched, so the caller can
/// put the selection back. After <see cref="Close"/> nothing commits.
/// </summary>
public sealed class ScoreSelection<T>
    where T : class
{
    private int _generation;
    private bool _closed;

    public T? Current { get; private set; }

    public object? CurrentKey { get; private set; }

    public object? PendingKey { get; private set; }

    public bool Loading => PendingKey is not null;

    /// <summary>Loads <paramref name="key"/> with <paramref name="load"/>. Errors of the latest load are rethrown; errors of overtaken loads are dropped.</summary>
    public async Task<SelectOutcome> SelectAsync(object key, Func<Task<T>> load)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(load);
        var generation = ++_generation;
        if (_closed)
        {
            return SelectOutcome.Stale;
        }

        if (Equals(key, CurrentKey))
        {
            PendingKey = null;
            return SelectOutcome.Unchanged;
        }

        PendingKey = key;
        T value;
        try
        {
            value = await load().ConfigureAwait(true);
        }
        catch when (generation != _generation || _closed)
        {
            return SelectOutcome.Stale;
        }
        catch
        {
            PendingKey = null;
            throw;
        }

        if (generation != _generation || _closed)
        {
            return SelectOutcome.Stale;
        }

        Current = value;
        CurrentKey = key;
        PendingKey = null;
        return SelectOutcome.Loaded;
    }

    /// <summary>Makes every load in flight stale; used when the window closes.</summary>
    public void Close()
    {
        _closed = true;
        _generation++;
        PendingKey = null;
    }
}

/// <summary>
/// Runs Verovio off the UI thread, one document at a time (the toolkit is not thread-safe), and disposes it only when no
/// load is running.
/// </summary>
public sealed class ScoreLoader : IDisposable
{
    private readonly Lock _lock = new();
    private readonly VerovioToolkit _toolkit;
    private readonly LayoutCache? _cache;
    private readonly bool _parallelTimeline;
    private VerovioToolkit? _timing;
    private bool _disposed;

    /// <param name="cache">Where Verovio's layouts are kept between loads (see <see cref="ScoreDocument.Load"/>), if anywhere.</param>
    /// <param name="parallelTimeline">
    /// A score laid out afresh gets its timeline from a second toolkit (made at the first such load, on the loading
    /// thread) while this one draws its pages (see <see cref="ScoreDocument.Load"/>).
    /// </param>
    public ScoreLoader(VerovioToolkit toolkit, LayoutCache? cache = null, bool parallelTimeline = true)
    {
        _toolkit = toolkit;
        _cache = cache;
        _parallelTimeline = parallelTimeline;
    }

    /// <param name="firstPage">See <see cref="ScoreDocument.Load"/>: the first page as soon as it is drawn (on the loading thread).</param>
    public Task<ScoreDocument> LoadAsync(string musicXml, int pageWidth = 2100, Action<SvgForDirect2D.Page>? firstPage = null) => Task.Run(() =>
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return ScoreDocument.Load(_toolkit, musicXml, pageWidth, cache: _cache, firstPage: firstPage,
                timing: _parallelTimeline ? () => _timing ??= new VerovioToolkit(_toolkit.ResourcePath) : null);
        }
    });

    /// <summary>Lays a loaded score out again at another page width (see <see cref="ScoreDocument.Render"/>).</summary>
    public Task<IReadOnlyList<SvgForDirect2D.Page>> RenderAsync(string musicXml, int pageWidth, IReadOnlyList<string>? measureIds = null) => Task.Run(() =>
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return ScoreDocument.Render(_toolkit, musicXml, pageWidth, measureIds: measureIds, cache: _cache);
        }
    });

    public void Dispose()
    {
        lock (_lock)
        {
            if (!_disposed)
            {
                _disposed = true;
                _toolkit.Dispose();
                _timing?.Dispose();
            }
        }
    }
}
