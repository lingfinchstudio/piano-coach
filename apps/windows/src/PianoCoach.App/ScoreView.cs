using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Svg;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Score;
using Windows.Foundation;
using Windows.UI;

namespace PianoCoach.App;

/// <summary>
/// Draws Verovio pages (normalized SVG) stacked vertically and colors notes by id. The zoom (50–200%, 100% = one SVG
/// pixel per DIP) sets the glyph size; Verovio lays the score out again for the view's width at that zoom, so the systems
/// reflow instead of being stretched. Following keeps the whole current system (everything drawn for it) in view.
/// </summary>
public sealed partial class ScoreView : UserControl
{
    private readonly ScrollViewer _scroller = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        // Ctrl + mouse wheel and touchpad pinch zoom the view; the zoom is then committed as a new layout (OnViewChanged).
        ZoomMode = ZoomMode.Enabled,
    };
    // Virtual: a long score is taller than the largest bitmap a CanvasControl can hold.
    private readonly CanvasVirtualControl _canvas = new() { ClearColor = ScoreTheme.Current.Paper.ToColor() };
    private readonly NoteStates _states = new();
    // The palette the paper, ink, note colours and tints are drawn in; a theme switch maps them to the new one.
    private ScorePalette _palette = ScoreTheme.Current;
    private IReadOnlyList<SvgForDirect2D.Page> _pages = [];
    private List<CanvasSvgDocument>? _documents;
    // Each page's systems in _documents, to leave out of a draw those outside its region.
    private List<List<SystemElement>>? _systemElements;
    // The pages' documents being parsed off the UI thread since they were set: a long score's took its first draw over
    // 60 ms on the UI thread. The draw waits only for what is left (null: none started, it parses them itself).
    private BackgroundParse<CanvasSvgDocument>? _parsing;

    // Null before the canvas has a device (the first draw then parses the pages itself); a failed parse yields null too.
    private BackgroundParse<CanvasSvgDocument>? Parse(IReadOnlyList<SvgForDirect2D.Page> pages)
    {
        if (!_canvas.ReadyToDraw || _canvas.Device is not { } device || pages.Count == 0)
        {
            return null;
        }

        // An ordinary failure is drawn the old way (which reports what is wrong); out of memory reaches the draw.
        var ink = _palette.Ink.Hex;
        return ParallelParse.Start(pages, p => CanvasSvgDocument.LoadFromXml(device, SvgForDirect2D.WithInk(p.Svg, ink)));
    }

    // A parse whose pages were replaced (an early page by the whole score, a layout by another) before a draw took it:
    // stopped, and a fatal error it met is thrown on the UI thread as the draw would have.
    private void DropParse()
    {
        if (_parsing is not { } old)
        {
            return;
        }

        _parsing = null;
        var ui = DispatcherQueue;
        _ = old.Abandon(e => ui?.TryEnqueue(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e)));
    }

    private readonly Dictionary<string, (int Page, SvgForDirect2D.MeasureBox Box)> _measureOf = [];
    private (int Page, SvgForDirect2D.MeasureBox Box)? _current;
    private readonly ScrollOwnership _scrolls = new();
    // Every system in score order, in SVG pixels from the score top (a page is drawn _draw DIPs per SVG pixel).
    private List<SystemBand> _systems = [];
    private readonly Dictionary<(int Page, int System), int> _systemIndex = [];
    private double _draw = 1;
    private double _left;
    private int _zoom = ScoreZoom.Default;
    private Func<int, Task<IReadOnlyList<SvgForDirect2D.Page>>>? _renderer;
    private int _renderGeneration;
    private int _laidOutWidth;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _renderTimer;

    // Room kept above and below the current system when following.
    private const double FollowMargin = 8;

    /// <summary>A system's vertical extent: everything drawn for it (Top/Bottom) and its staff lines.</summary>
    private readonly record struct SystemBand(double Top, double Bottom, double StaffTop, double StaffBottom);

    /// <summary>False while the user has scrolled away; <see cref="ResumeFollow"/> turns it back on.</summary>
    public bool Following { get; private set; } = true;

    public event EventHandler? FollowChanged;

    /// <summary>Raised with the reason when the score cannot be laid out again; it keeps its previous layout.</summary>
    public event EventHandler<string>? RenderFailed;

    /// <summary>Raised with the id of the drawn note or rest nearest a click while <see cref="PickNotes"/> is on.</summary>
    public event EventHandler<string>? NoteClicked;

    /// <summary>Where the last picked note was clicked, in this view's coordinates.</summary>
    public Windows.Foundation.Point PickedAt { get; private set; }

    /// <summary>When on, clicking the score picks the nearest note or rest (<see cref="NoteClicked"/>).</summary>
    public bool PickNotes { get; set; }

    /// <summary>Raised when the zoom changes (buttons, keys, Ctrl + wheel or pinch).</summary>
    public event EventHandler? ZoomChanged;

    /// <summary>Raised after each drawing pass (the perf run times feedback by it).</summary>
    public event Action<ScoreDrawn>? Drawn;

    /// <summary>Raised when a new layout is shown, with the <see cref="Stopwatch"/> timestamp its Verovio work started.</summary>
    public event Action<long>? LaidOut;

    /// <summary>What the last layout (<see cref="LaidOut"/>) was asked for: widths, view and zoom (perf diagnostics).</summary>
    public string LastLayoutCause { get; private set; } = "";

    /// <summary>Pages in the current layout.</summary>
    public int PageCount => _pages.Count;

    private double _documentsMs;

    /// <summary>Counts content changes (each one invalidates the canvas); a <see cref="ScoreDrawn"/> carries the count it drew.</summary>
    public long Generation { get; private set; }

    private void InvalidateContent()
    {
        Generation++;
        _canvas.Invalidate();
    }

    // Win2D takes regions only of a canvas that is in the visual tree and shown: its own Visibility is not enough, a
    // collapsed ancestor (the practice page behind Detail) leaves it loaded, visible and sized, and a region then crashed
    // the app natively.
    private bool CanvasShown()
    {
        if (!_canvas.IsLoaded || _canvas.XamlRoot is null)
        {
            return false;
        }

        for (DependencyObject? e = _canvas; e is not null; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e))
        {
            if (e is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    // Redraws only the systems around these measures (a note's head, stem, accidentals and its measure's highlight are
    // drawn inside its system): one note's feedback no longer redraws every page in view. Unknown places redraw it all.
    private void InvalidateMeasures(List<(int Page, SvgForDirect2D.MeasureBox Box)?> measures)
    {
        if (measures.Count == 0)
        {
            return;
        }

        // Regions only on a canvas in view at its set size that has drawn these pages: a score is often loaded behind
        // another page (Win2D does not take regions of a canvas not laid out), and a first draw draws it all anyway.
        if (_documents is null || !CanvasShown()
            || Math.Abs(_canvas.ActualWidth - _canvas.Width) > 0.5 || Math.Abs(_canvas.ActualHeight - _canvas.Height) > 0.5
            || measures.Any(m => m is null || m.Value.Page >= _pages.Count))
        {
            InvalidateContent();
            return;
        }

        Generation++;
        // One region per system (the union of its changed measures): each region draws the systems it touches.
        foreach (var group in measures.Select(m => m!.Value).GroupBy(m => (m.Page, m.Box.System)))
        {
            var page = group.Key.Page;
            var w = _pages[page].Width * _draw;
            var h = PageHeight(page);
            var top = PageTop(page);
            var (from, to) = _pages[page].Systems?.FirstOrDefault(s => s.Index == group.Key.System) is { } system
                ? (system.Top, system.Bottom)
                : (group.Min(m => m.Box.Top), group.Max(m => m.Box.Bottom));
            // Win2D rejects a region outside the canvas.
            var pad = 0.03 * w;
            var x0 = Math.Clamp(_left + (group.Min(m => m.Box.Left) * w) - pad, 0, _canvas.Width);
            var y0 = Math.Clamp(top + (from * h) - pad, 0, _canvas.Height);
            var x1 = Math.Clamp(_left + (group.Max(m => m.Box.Right) * w) + pad, x0, _canvas.Width);
            var y1 = Math.Clamp(top + (to * h) + pad, y0, _canvas.Height);
            if (x1 > x0 && y1 > y0)
            {
                _canvas.Invalidate(new Rect(x0, y0, x1 - x0, y1 - y0));
            }
        }
    }

    /// <summary>The tint of the current measure: the accent, light enough that every note on it stays readable.</summary>
    public Color MeasureColor => _palette.Accent.ToColor(_palette.MeasureAlpha);

    /// <summary>The light tint of mistake hotspot measures (R10.6), distinct from the current measure.</summary>
    public Color TintColor => _palette.Timing.ToColor(_palette.TintAlpha);

    private IReadOnlyList<string> _tintNotes = [];

    /// <summary>Tints every drawn measure holding one of <paramref name="noteIds"/> (R10.6); empty clears the tint.</summary>
    public void SetTint(IEnumerable<string> noteIds)
    {
        _tintNotes = [.. noteIds];
        InvalidateContent();
        ShowFollowState();
    }

    private List<(int Page, SvgForDirect2D.MeasureBox Box)> Tinted() =>
        [.. _tintNotes.Where(_measureOf.ContainsKey).Select(n => _measureOf[n]).Distinct()];

    /// <summary>Zoom in percent (<see cref="ScoreZoom.Min"/>–<see cref="ScoreZoom.Max"/>).</summary>
    public int ZoomPercent => _zoom;

    /// <summary>Whether a layout <paramref name="laidOut"/> units wide still fits a view that wants <paramref name="wanted"/> (it is kept, not laid out again).</summary>
    public static bool Fits(int wanted, int laidOut) => Math.Abs(wanted - laidOut) <= Math.Max(10, laidOut / 100);

    /// <summary>The Verovio page width (its units) that fills the view's width at the current zoom.</summary>
    public int WantedPageWidth => ScoreDocument.PageWidthFor(Width0 * 100 / _zoom);

    public ScoreView()
    {
        _scroller.Content = _canvas;
        Content = _scroller;
        _canvas.RegionsInvalidated += OnRegionsInvalidated;
        _canvas.CreateResources += (_, _) =>
        {
            _documents = null; // a new device: documents of the old one are lost
            DropParse();
        };
        _canvas.PointerPressed += OnPointerPressed;
        _canvas.Tapped += OnTapped;
        // A changed section redraws its measures and tells UI tests where its handles now are.
        Section = new ScoreSectionOverlay(_canvas, HitMeasure, MeasureRect, ids =>
        {
            InvalidateMeasures([.. ids.Select(MeasureOf)]);
            ShowFollowState();
        });
        _canvas.Holding += (_, e) => e.Handled = Section.Hold(e);
        _scroller.SizeChanged += (_, _) => { _scrolls.LayoutStarted(); Relayout(); ShowCurrent(); ScheduleRender(); };
        _scroller.ViewChanged += OnViewChanged;
        SetZoomLimits();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_scroller, "ScoreScroller");
        Loaded += (_, _) =>
        {
            ScoreTheme.Changed += OnPaletteChanged;
            FollowPalette();
        };
        Unloaded += (_, _) =>
        {
            ScoreTheme.Changed -= OnPaletteChanged;
            _renderTimer?.Stop();
            _canvas.RemoveFromVisualTree();
        };
    }

    private void OnPaletteChanged(object? sender, ScorePalette previous) => FollowPalette();

    /// <summary>
    /// Follows a live theme switch (docs/ux.md: the score is near-black with light notes in dark): the paper, the
    /// pages' ink (they are parsed again with it) and each coloured note's state in the new palette.
    /// </summary>
    private void FollowPalette()
    {
        var next = ScoreTheme.Current;
        if (next == _palette)
        {
            return;
        }

        _palette = next;
        _canvas.ClearColor = next.Paper.ToColor();

        _documents = null;
        _systemElements = null;
        DropParse();
        _parsing = Parse(_pages);
        InvalidateContent();
    }

    private bool _layoutHeld;

    /// <summary>
    /// On while another score loads to replace this one: this one is not laid out again for a new width or zoom (that
    /// layout would be thrown away, and would keep Verovio from the new score). <see cref="SetPages"/> turns it off; turned
    /// off without one (the load failed), the score is laid out again if the view now asks for it.
    /// </summary>
    public bool HoldLayout
    {
        get => _layoutHeld;
        set
        {
            _layoutHeld = value;
            ScheduleRender();
        }
    }

    /// <summary>
    /// Shows a newly loaded score. <paramref name="render"/> lays it out again at a Verovio page width (for another view
    /// width or zoom); its results for an older score or layout are ignored.
    /// </summary>
    public void SetPages(IReadOnlyList<SvgForDirect2D.Page> pages, Func<int, Task<IReadOnlyList<SvgForDirect2D.Page>>>? render = null)
    {
        _layoutHeld = false;
        _early = false;
        ShowPages(pages, render);
    }

    // True while the view shows only the early first page of a score still loading (ShowEarly).
    private bool _early;

    /// <summary>The <see cref="Generation"/> of the last <see cref="ShowEarly"/>; its draws are marked <see cref="ScoreDrawn.Early"/>.</summary>
    public long EarlyGeneration { get; private set; }

    /// <summary>
    /// Shows the first page of a score that is still loading, before its other pages are drawn; <see cref="SetPages"/>
    /// then shows the whole score. It is not laid out again for another width or zoom meanwhile.
    /// </summary>
    public void ShowEarly(SvgForDirect2D.Page page)
    {
        _early = true;
        ShowPages([page], null);
        EarlyGeneration = Generation;
    }

    private void ShowPages(IReadOnlyList<SvgForDirect2D.Page> pages, Func<int, Task<IReadOnlyList<SvgForDirect2D.Page>>>? render)
    {
        _renderGeneration++;
        _renderTimer?.Stop();
        _renderer = render;
        _states.Clear();
        _current = null;
        _scrolls.LayoutStarted();
        UsePages(pages);
        Relayout();
        SetFollowing(true);
        ScrollTo(0, disableAnimation: true);
        ScheduleRender();
    }

    private void UsePages(IReadOnlyList<SvgForDirect2D.Page> pages)
    {
        _pages = pages;
        _documents = null;
        DropParse();
        _parsing = Parse(pages);
        _laidOutWidth = pages.Count > 0 ? ScoreDocument.PageWidthFor(pages.Max(p => p.Width)) : 0;
        _measureOf.Clear();
        for (var i = 0; i < pages.Count; i++)
        {
            if (pages[i].Measures is not { } boxes || pages[i].MeasureOfNote is not { } of)
            {
                continue;
            }

            foreach (var (note, m) in of)
            {
                _measureOf[note] = (i, boxes[m]);
            }

            foreach (var box in boxes)
            {
                _measureOf[box.Id] = (i, box);
            }
        }
        BuildSystems();
    }

    /// <summary>Sets the zoom (clamped to 50–200%) and keeps the current measure in view.</summary>
    public void SetZoom(int percent)
    {
        percent = ScoreZoom.Clamp(percent);
        if (percent == _zoom)
        {
            return;
        }

        _zoom = percent;
        _scrolls.LayoutStarted();
        SetZoomLimits();
        Relayout();
        ShowCurrent();
        ScheduleRender();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetZoomLimits()
    {
        _scroller.MinZoomFactor = (float)ScoreZoom.Min / _zoom;
        _scroller.MaxZoomFactor = (float)ScoreZoom.Max / _zoom;
    }

    /// <summary>
    /// Draws the same score again with <paramref name="render"/> (the same notes and ids, for example with fingering
    /// shown or hidden); the place, following and note colours stay. Until it is done the current drawing stays.
    /// </summary>
    public void Rerender(Func<int, Task<IReadOnlyList<SvgForDirect2D.Page>>> render)
    {
        _renderTimer?.Stop();
        _renderer = render;
        if (_pages.Count > 0)
        {
            _ = RenderAsync();
        }
    }

    // Lays the score out again (debounced) when the view's width or the zoom asks for another page width.
    private void ScheduleRender()
    {
        if (_layoutHeld || _renderer is null || _pages.Count == 0 || _scroller.ActualWidth <= 1)
        {
            _renderTimer?.Stop();
            return;
        }

        if (Fits(WantedPageWidth, _laidOutWidth))
        {
            _renderTimer?.Stop();
            return;
        }

        if (_renderTimer is null)
        {
            _renderTimer = DispatcherQueue.CreateTimer();
            _renderTimer.Interval = TimeSpan.FromMilliseconds(250);
            _renderTimer.IsRepeating = false;
            _renderTimer.Tick += (_, _) => _ = RenderAsync();
        }
        _renderTimer.Stop();
        _renderTimer.Start();
    }

    private async Task RenderAsync()
    {
        if (_renderer is not { } render)
        {
            return;
        }

        var generation = ++_renderGeneration;
        var started = Stopwatch.GetTimestamp();
        var width = WantedPageWidth;
        LastLayoutCause = $"wanted {width}, laid out {_laidOutWidth}, view {_scroller.ActualWidth:0.#} px shown {CanvasShown()}, zoom {_zoom}, held {_layoutHeld}";
        var (pages, error) = await ScoreRelayout.TryAsync(render, width);
        if (generation != _renderGeneration || render != _renderer)
        {
            return;
        }

        if (pages is null)
        {
            // Null error: the window is closing. Otherwise keep the current layout and say why.
            if (error is not null)
            {
                RenderFailed?.Invoke(this, error);
            }
            return;
        }

        var currentId = _current?.Box.Id;
        // A user who scrolled during the zoom or resize keeps their place (in proportion), not the current measure.
        var keep = _scrolls.UserMoved && !Following ? _scroller.VerticalOffset / Math.Max(1, _canvas.Height) : (double?)null;
        UsePages(pages);
        _current = currentId is not null && _measureOf.TryGetValue(currentId, out var m) ? m : null;
        Relayout();
        if (keep is { } k)
        {
            ScrollTo(k * _canvas.Height, disableAnimation: true);
            ShowFollowState();
        }
        else
        {
            ShowCurrent();
        }
        LaidOut?.Invoke(started);
        ScheduleRender(); // the view may have changed again while Verovio worked
    }

    /// <summary>
    /// Highlights the measure of <paramref name="noteId"/> (null clears it) and, while following, scrolls so
    /// its whole system (and the next one when there is room) is visible (R8.11).
    /// </summary>
    public void Follow(string? noteId)
    {
        (int, SvgForDirect2D.MeasureBox)? next = noteId is not null && _measureOf.TryGetValue(noteId, out var m) ? m : null;
        if (next is null && noteId is not null)
        {
            return;
        }

        if (!Equals(next, _current))
        {
            InvalidateMeasures([_current, next]);
            _current = next;
        }
        ScrollToCurrent();
    }

    /// <summary>Turns following back on and (with <paramref name="jump"/>) scrolls to the current measure.</summary>
    public void ResumeFollow(bool jump = true)
    {
        SetFollowing(true);
        if (jump)
        {
            ScrollToCurrent(force: true);
        }
        else
        {
            _current = null;
            InvalidateContent();
        }
    }

    private void SetFollowing(bool on)
    {
        if (Following == on)
        {
            return;
        }

        Following = on;
        FollowChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The scroll position in DIPs, kept across a reload with <see cref="KeepScroll"/>.</summary>
    public double ScrollOffset => _scroller.VerticalOffset;

    /// <summary>After <see cref="SetPages"/> of a reloaded score: back to the old scroll position and follow state, once laid out.</summary>
    public void KeepScroll(double offset, bool following)
    {
        SetFollowing(following);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => AppLog.Current.Guard("Score scroll", () =>
        {
            ScrollTo(offset, disableAnimation: true);
            ShowFollowState();
        }));
    }

    private double PageTop(int page) => Enumerable.Range(0, page).Sum(PageHeight);

    private void BuildSystems()
    {
        _systems = [];
        _systemIndex.Clear();
        double offset = 0;
        for (var i = 0; i < _pages.Count; i++)
        {
            var h = _pages[i].Height;
            var systems = _pages[i].Systems is { Count: > 0 } known ? known
                : (_pages[i].Measures ?? []).GroupBy(b => b.System).OrderBy(g => g.Key)
                    .Select(g => new SvgForDirect2D.SystemBox(g.Key, g.Min(b => b.Top), g.Max(b => b.Bottom), g.Min(b => b.Top), g.Max(b => b.Bottom)))
                    .ToList();
            foreach (var system in systems)
            {
                _systemIndex[(i, system.Index)] = _systems.Count;
                _systems.Add(new SystemBand(offset + (system.Top * h), offset + (system.Bottom * h),
                    offset + (system.StaffTop * h), offset + (system.StaffBottom * h)));
            }
            offset += h;
        }
    }

    /// <summary>Scrolls to the current measure's system even when not following (zoom and re-layout keep it in view).</summary>
    private void ShowCurrent()
    {
        if (_current is null || _scroller.ViewportHeight <= 0)
        {
            ShowFollowState();
            return;
        }

        var (top, _, _) = CurrentSpan();
        ScrollTo(top, disableAnimation: true);
        ShowFollowState();
    }

    private void ScrollToCurrent(bool force = false)
    {
        if (!Following || _current is null || _scroller.ViewportHeight <= 0)
        {
            ShowFollowState();
            return;
        }

        // The whole current system and, if both fit, the next one; the current system goes to the top of the view.
        var (top, currentBottom, bottom) = CurrentSpan();
        var needed = bottom - top <= _scroller.ViewportHeight ? bottom : currentBottom;
        if (!InView(top, needed) || force)
        {
            ScrollTo(top, disableAnimation: false);
        }

        ShowFollowState();
    }

    private bool InView(double top, double bottom)
    {
        var view = _scroller.VerticalOffset;
        return top >= view - 1 && bottom <= view + _scroller.ViewportHeight + 1;
    }

    // Tells UI tests where following is: the page of the current measure, whether it and the next system are in view,
    // where the whole current system is in the view (DIPs from the view's top), how many systems are wholly in view and
    // the zoom.
    private void ShowFollowState()
    {
        var view = _scroller.VerticalOffset;
        var height = _scroller.ViewportHeight;
        var whole = _systems.Count(b => (b.Top * _draw) >= view - 1 && (b.Bottom * _draw) <= view + height + 1);
        string state;
        if (_current is { } c)
        {
            var (top, currentBottom, bottom) = CurrentSpan();
            state = $"Following measure {c.Box.Id} on page {c.Page + 1} of {_pages.Count}; current and next system " +
                $"{(height > 0 && InView(top, bottom) ? "visible" : "not visible")}; current system " +
                FormattableString.Invariant($"{(int)Math.Round(top - view)}-{(int)Math.Round(currentBottom - view)} of {(int)Math.Round(height)}; ");
        }
        else
        {
            state = "No current measure; ";
        }
        state += FormattableString.Invariant($"{whole} systems in view; zoom {_zoom}%; {Tinted().Count} measures tinted");
        // Where the first note head is (DIPs from the view's top left), so UI tests can click a note like a user.
        if (_pages.Count > 0 && _pages[0].Heads is [var head, ..])
        {
            var at = _canvas.TransformToVisual(_scroller)
                .TransformPoint(new Windows.Foundation.Point(_left + (head.X * _pages[0].Width * _draw), head.Y * PageHeight(0)));
            state += FormattableString.Invariant($"; first note at {Math.Round(at.X)},{Math.Round(at.Y)}");
        }

        state += SectionState(view, height);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(_scroller, state);
    }

    // For UI tests selecting a section like a user: how many measures the section shows, the middle of its A and B handle
    // lines, and a clear spot in each measure in view (DIPs from the view's top left) by its number.
    private string SectionState(double view, double height)
    {
        var text = FormattableString.Invariant($"; section {Section.Ids.Count} measures");
        if (MeasureName is not { } name || height <= 0 || _pages.Count == 0)
        {
            return text;
        }

        var toView = _canvas.TransformToVisual(_scroller);
        foreach (var (label, line) in new[] { ("A", Section.StartLine()), ("B", Section.EndLine()) })
        {
            if (line is { } l)
            {
                var at = toView.TransformPoint(new Windows.Foundation.Point(l.X, (l.Top + l.Bottom) / 2));
                text += FormattableString.Invariant($"; handle {label}@{Math.Round(at.X)},{Math.Round(at.Y)}");
            }
        }

        var shown = new List<string>();
        foreach (var (id, (page, _)) in _measureOf.Where(m => m.Key == m.Value.Box.Id))
        {
            if (MeasureRect(id) is not { } r || r.Top < view || r.Bottom > view + height || name(id) is not { } number)
            {
                continue;
            }

            var at = toView.TransformPoint(ClearSpot(page, r));
            shown.Add(FormattableString.Invariant($"{number}@{Math.Round(at.X)},{Math.Round(at.Y)}"));
        }

        return shown.Count > 0 ? text + "; measures " + string.Join(' ', shown) : text;
    }

    // A point in a measure's middle rows farthest from its page's note heads (a press there selects the measure rather
    // than offering a note's finger), for the E2E's measure positions.
    private Windows.Foundation.Point ClearSpot(int page, Rect r)
    {
        var w = _pages[page].Width * _draw;
        var h = PageHeight(page);
        var top = PageTop(page);
        var heads = (_pages[page].Heads ?? []).Select(n => new Windows.Foundation.Point(_left + (n.X * w), top + (n.Y * h))).ToList();
        var best = new Windows.Foundation.Point(r.X + (r.Width / 2), r.Y + (r.Height / 2));
        var bestDistance = -1.0;
        for (var i = 1; i < 8; i++)
        {
            for (var j = 3; j < 6; j++) // the middle rows: away from anything drawn over the score's edges
            {
                var spot = new Windows.Foundation.Point(r.X + (r.Width * i / 8), r.Y + (r.Height * j / 8));
                var distance = heads.Count == 0 ? 0 : heads.Min(n => Math.Sqrt(Math.Pow(n.X - spot.X, 2) + Math.Pow(n.Y - spot.Y, 2)));
                if (distance > bestDistance)
                {
                    (best, bestDistance) = (spot, distance);
                }
            }
        }

        return best;
    }
    // Vertical span (DIPs, with a margin) of everything drawn for the current measure's system, and the bottom of the
    // next system (which may start the next page; the current one's if it is the last).
    private (double Top, double CurrentBottom, double Bottom) CurrentSpan()
    {
        var c = _current!.Value;
        if (!_systemIndex.TryGetValue((c.Page, c.Box.System), out var k))
        {
            var y = PageTop(c.Page) + (c.Box.Top * PageHeight(c.Page));
            return (y, y, y);
        }
        var current = _systems[k];
        var next = k + 1 < _systems.Count ? _systems[k + 1] : current;
        return (Math.Max(0, (current.Top * _draw) - FollowMargin), (current.Bottom * _draw) + FollowMargin, (next.Bottom * _draw) + FollowMargin);
    }

    private void ScrollTo(double offset, bool disableAnimation)
    {
        var clamped = Math.Clamp(offset, 0, Math.Max(0, _canvas.Height - _scroller.ViewportHeight));
        _scrolls.Ours(clamped);
        _scroller.ChangeView(null, clamped, null, disableAnimation);
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (e.IsIntermediate)
        {
            return;
        }

        // Ctrl + wheel or a pinch zoomed the drawing: make it the new zoom and lay the score out for it.
        if (Math.Abs(_scroller.ZoomFactor - 1) > 0.001)
        {
            var factor = _scroller.ZoomFactor;
            _scrolls.OursAnywhere();
            _scroller.ChangeView(null, null, 1f, true);
            SetZoom(ScoreZoom.Clamp(_zoom * factor));
            return;
        }

        ShowFollowState();
        // The user scrolled (possibly during, or instead of, one of our own scrolls, zooms or re-layouts).
        if (_scrolls.Settled(_scroller.VerticalOffset) && _current is not null)
        {
            SetFollowing(false);
        }
    }

    /// <summary>Replaces every note state with <paramref name="states"/>; other notes go back to the ink.</summary>
    internal void SetStates(IReadOnlyDictionary<string, NoteState> states)
    {
        var changed = new List<(int, SvgForDirect2D.MeasureBox)?>();
        foreach (var id in _states.Set(states))
        {
            Apply(id, ColorOf(id));
            changed.Add(MeasureOf(id));
        }
        InvalidateMeasures(changed);
    }

    // The colour a note is drawn in now, worked out from its state in the current palette.
    private Color? ColorOf(string id) => _states.ColorOf(id, _palette)?.ToColor();

    private (int, SvgForDirect2D.MeasureBox)? MeasureOf(string id) => _measureOf.TryGetValue(id, out var m) ? m : null;

    private void OnPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch)
        {
            return; // a touch press may start a scroll: a tap or a hold arrives as its own event
        }

        if ((NotesPickable && PickNote(e.GetCurrentPoint(_canvas).Position, e.GetCurrentPoint(this).Position)) || Section.Press(e))
        {
            e.Handled = true;
        }
    }

    // A touch tap: a note's head is the note's; elsewhere it selects the section.
    private void OnTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (e.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch
            && ((NotesPickable && PickNote(e.GetPosition(_canvas), e.GetPosition(this))) || Section.Tap(e)))
        {
            e.Handled = true;
        }
    }

    private bool NotesPickable => PickNotes && (NotePicking?.Invoke() ?? true);

    /// <summary>
    /// While on (with <see cref="PickNotes"/>), a click near a note picks it rather than selecting a section; null means
    /// always. The owner turns it off while notes have nothing to offer (fingering hidden, no quick fix).
    /// </summary>
    public Func<bool>? NotePicking { get; set; }

    /// <summary>The section drawn on the score and its pointer gestures (docs/ux.md Section).</summary>
    internal ScoreSectionOverlay Section { get; }

    /// <summary>Names a drawn measure (its number) for UI tests reading where measures are; null leaves them out.</summary>
    public Func<string, string?>? MeasureName { get; set; }

    // The drawn measure under a canvas point; with `nearest` the closest one (a drag in progress).
    private string? HitMeasure(Windows.Foundation.Point point, bool nearest)
    {
        double top = 0;
        for (var i = 0; i < _pages.Count; i++)
        {
            var h = PageHeight(i);
            if (point.Y < top + h || i == _pages.Count - 1)
            {
                var w = _pages[i].Width * _draw;
                if (w <= 0 || h <= 0)
                {
                    return null;
                }

                return MeasureHit.At(_pages[i], (point.X - _left) / w, (point.Y - top) / h, nearest)?.Id;
            }

            top += h;
        }

        return null;
    }

    // Where a drawn measure is on the canvas.
    private Rect? MeasureRect(string id)
    {
        if (!_measureOf.TryGetValue(id, out var m) || m.Page >= _pages.Count)
        {
            return null;
        }

        var w = _pages[m.Page].Width * _draw;
        var h = PageHeight(m.Page);
        return new Rect(_left + (m.Box.Left * w), PageTop(m.Page) + (m.Box.Top * h), (m.Box.Right - m.Box.Left) * w, (m.Box.Bottom - m.Box.Top) * h);
    }

    // A note under a click or tap (on its head, MeasureHit.NoteAt) is offered to the owner (fingering, quick fix).
    private bool PickNote(Windows.Foundation.Point point, Windows.Foundation.Point inView)
    {
        double top = 0;
        for (var i = 0; i < _pages.Count; i++)
        {
            var h = PageHeight(i);
            if (point.Y < top + h || i == _pages.Count - 1)
            {
                var w = _pages[i].Width * _draw;
                if (w > 0 && h > 0 && MeasureHit.NoteAt(_pages[i], (point.X - _left) / w, (point.Y - top) / h, w, h) is { } id)
                {
                    PickedAt = inView;
                    NoteClicked?.Invoke(this, id);
                    return true;
                }

                return false;
            }

            top += h;
        }

        return false;
    }

    private double Width0 => ViewWidth();

    /// <summary>
    /// The width the view will have when shown, asked while it is not (a collapsed ancestor, such as the practice page
    /// behind the library, leaves it unmeasured); 0 when unknown. A score imported off Practice is then laid out, and its
    /// layout kept, at the width its first open draws.
    /// </summary>
    public Func<double>? HiddenWidth { get; set; }

    private double ViewWidth()
    {
        if (_scroller.ActualWidth > 1 && CanvasShown())
        {
            return _scroller.ActualWidth;
        }

        return HiddenWidth?.Invoke() is double hidden && hidden > 1 ? hidden : Math.Max(1, _scroller.ActualWidth);
    }

    /// <summary>
    /// The width the margins, padding and borders between <paramref name="ancestor"/> and this view take; null when it
    /// is not an ancestor that passes its width straight down (through single columns only).
    /// </summary>
    public double? InsetWithin(FrameworkElement ancestor)
    {
        var inset = Across(Margin) + Inside(this);
        for (var e = (FrameworkElement)this; Up(e) is { } parent; e = parent)
        {
            if (ReferenceEquals(parent, ancestor))
            {
                return inset + Inside(parent);
            }

            if (parent is Grid { ColumnDefinitions.Count: > 1 } or StackPanel { Orientation: Orientation.Horizontal } or ScrollViewer or Canvas)
            {
                return null;
            }

            inset += Across(parent.Margin) + Inside(parent);
        }

        return null;

        static double Across(Thickness t) => t.Left + t.Right;
        static double Inside(FrameworkElement e) => e switch
        {
            Control c => Across(c.Padding) + Across(c.BorderThickness),
            Border b => Across(b.Padding) + Across(b.BorderThickness),
            Grid g => Across(g.Padding) + Across(g.BorderThickness),
            StackPanel s => Across(s.Padding) + Across(s.BorderThickness),
            _ => 0,
        };
        static FrameworkElement? Up(FrameworkElement e) =>
            (e.Parent ?? Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e)) as FrameworkElement;
    }

    private double PageHeight(int i) => _pages[i].Height * _draw;

    // DIPs per SVG pixel: the zoom, or less while a wider layout (from before a resize or zoom) waits to be redone.
    private void Relayout()
    {
        var widest = _pages.Count > 0 ? Math.Max(1, _pages.Max(p => p.Width)) : Width0;
        _draw = Math.Min(_zoom / 100.0, Width0 / widest);
        _left = Math.Max(0, (Width0 - (widest * _draw)) / 2);
        _canvas.Width = Width0;
        _canvas.Height = Math.Max(1, Enumerable.Range(0, _pages.Count).Sum(PageHeight));
        // A shorter score pulls the view up to its new end: that move is ours.
        var end = Math.Max(0, _canvas.Height - _scroller.ViewportHeight);
        if (_scroller.VerticalOffset > end + 0.5)
        {
            _scrolls.Ours(end);
        }
        // Measure now, so a scroll right after this lands where it was asked to rather than clamped to the old height.
        _scroller.UpdateLayout();
        InvalidateContent();
    }

    /// <summary>Number of notes coloured now (kept across a reparse and reapplied to the new documents).</summary>
    public int ColourCount => _states.Count;

    // Soak test only: the next colour restore after a reparse fails as on a lost graphics device (ST-3W).
    private bool _failNextRestore;

    /// <summary>
    /// Soak test only: drops the parsed documents as a lost device does, and makes restoring the colours onto the new
    /// ones fail once with the device-gone error; the view must abort that drawing pass and draw again.
    /// </summary>
    public void SimulateDeviceLossOnRestore()
    {
        _failNextRestore = true;
        _documents = null;
        DropParse();
        InvalidateContent();
    }

    // False when the graphics device is gone: the documents are dropped and a new drawing pass is queued.
    private bool Apply(string id, Color? color, bool restoring = false)
    {
        if (_documents is null)
        {
            return true;
        }

        // A note on a known page is looked for there only (a miss costs Win2D an exception per page).
        IEnumerable<CanvasSvgDocument> docs = _measureOf.TryGetValue(id, out var at) && at.Page < _documents.Count ? [_documents[at.Page]] : _documents;
        try
        {
            if (restoring && _failNextRestore)
            {
                _failNextRestore = false;
#pragma warning disable CA2201 // the test fault must be the very error Win2D throws on a lost device
                throw new System.Runtime.InteropServices.COMException("Test: device lost while restoring colours", unchecked((int)0x8000FFFF));
#pragma warning restore CA2201
            }

            foreach (var doc in docs)
            {
                if (Find(doc, id) is not { } element)
                {
                    continue;
                }

                if (color is { } c)
                {
                    element.SetColorAttribute("fill", c);
                    element.SetColorAttribute("stroke", c);
                }
                else
                {
                    element.RemoveAttribute("fill");
                    element.RemoveAttribute("stroke");
                }
            }
        }
        catch (System.Runtime.InteropServices.COMException ex) when (DeviceGone(ex.HResult))
        {
            // The device was lost (a locked desktop, a driver reset) before Win2D re-created it: the colours are kept in
            // _colors and applied to the documents parsed for the new device. Note feedback must not throw from here.
            AppLog.Current.Info($"Score colour not applied, the graphics device is gone (0x{ex.HResult:X8}: {ex.Message}); redrawing");
            _documents = null;
            _systemElements = null;
            DropParse();
            // Not ScheduleRender: that lays out again only when the width changed. A new pass parses again for the
            // (possibly new) device; Win2D also invalidates the canvas when it re-creates resources.
            DispatcherQueue.TryEnqueue(InvalidateContent);
            return false;
        }

        return true;
    }

    private static bool DeviceGone(int hr) =>
        hr is unchecked((int)0x8000FFFF) or unchecked((int)0x887A0005) or unchecked((int)0x887A0006) or unchecked((int)0x887A0007)
            or unchecked((int)0x8899000C);

    // Win2D throws E_INVALIDARG instead of returning null when the id is on another page.
    private static CanvasSvgNamedElement? Find(CanvasSvgDocument doc, string id)
    {
        try
        {
            return doc.FindElementById(id);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void OnRegionsInvalidated(CanvasVirtualControl sender, CanvasRegionsInvalidatedEventArgs args)
    {
        var start = Stopwatch.GetTimestamp();
        var generation = Generation;
        var early = _early;
        _documentsMs = 0;
        double surfaceMs = 0;
        var aborted = false;
        foreach (var region in args.InvalidatedRegions)
        {
            var opened = Stopwatch.GetTimestamp();
            var ds = sender.CreateDrawingSession(region);
            try
            {
                surfaceMs += Stopwatch.GetElapsedTime(opened).TotalMilliseconds;
                if (!Draw(sender, ds, region))
                {
                    aborted = true;
                    break;
                }
            }
            catch (Exception ex) when (DrawFailed(ex))
            {
            }
            finally
            {
                var closing = Stopwatch.GetTimestamp();
                ds.Dispose();
                surfaceMs += Stopwatch.GetElapsedTime(closing).TotalMilliseconds;
            }
        }
        // An aborted pass drew no score: it is not reported, so nothing waiting for a drawing takes it for one.
        if (!aborted)
        {
            Drawn?.Invoke(new ScoreDrawn(Stopwatch.GetTimestamp(), Stopwatch.GetElapsedTime(start).TotalMilliseconds, _documentsMs, generation, surfaceMs, early));
        }
    }

    // Win2D drops an exception thrown from a drawing pass without a trace: log it (the filter does not catch it).
    private static bool DrawFailed(Exception ex)
    {
        AppLog.Current.Error("Score drawing pass failed", ex);
        return false;
    }

    // False when the pass was aborted because the graphics device is gone (another pass is queued).
    private bool Draw(CanvasVirtualControl sender, CanvasDrawingSession ds, Rect region)
    {
        if (_documents is null)
        {
            var start = Stopwatch.GetTimestamp();
            var parsing = _parsing;
            _parsing = null;
            var ink = _palette.Ink.Hex;
            _documents = parsing?.Result.GetAwaiter().GetResult() ?? [.. _pages.Select(p => CanvasSvgDocument.LoadFromXml(sender, SvgForDirect2D.WithInk(p.Svg, ink)))];
            _systemElements = [.. _documents.Select((d, i) => SystemElements(d, _pages[i]))];
            foreach (var id in _states.States.Keys)
            {
                if (!Apply(id, ColorOf(id), restoring: true))
                {
                    return false;
                }
            }
            _documentsMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        foreach (var (page, box) in Tinted())
        {
            var w = _pages[page].Width * _draw;
            ds.FillRectangle((float)(_left + (box.Left * w)), (float)(PageTop(page) + (box.Top * PageHeight(page))),
                (float)((box.Right - box.Left) * w), (float)((box.Bottom - box.Top) * PageHeight(page)), TintColor);
        }

        Section.Draw(ds, _palette.Accent.ToColor());

        if (_current is { } c)
        {
            var top = PageTop(c.Page);
            var h0 = PageHeight(c.Page);
            var w0 = _pages[c.Page].Width * _draw;
            ds.FillRectangle(
                (float)(_left + (c.Box.Left * w0)), (float)(top + (c.Box.Top * h0)),
                (float)((c.Box.Right - c.Box.Left) * w0), (float)((c.Box.Bottom - c.Box.Top) * h0), MeasureColor);
        }
        double y = 0;
        for (var i = 0; i < _documents.Count; i++)
        {
            var h = PageHeight(i);
            if (y + h < region.Top || y > region.Bottom)
            {
                y += h;
                continue;
            }

            ds.Transform = Matrix3x2.CreateTranslation((float)_left, (float)y);
            ShowSystemsIn(i, (region.Top - y) / h, (region.Bottom - y) / h);
            ds.DrawSvg(_documents[i], new Size(_pages[i].Width * _draw, h));
            y += h;
        }
        ds.Transform = Matrix3x2.Identity;
        return true;
    }

    // Drawing a page walks all of it even for a small region (tens of ms per pass in software rendering): systems wholly
    // outside the region (page fractions from..to) are not drawn. A system's box holds everything drawn for it.
    private void ShowSystemsIn(int page, double from, double to)
    {
        if (_systemElements is null || page >= _systemElements.Count)
        {
            return;
        }

        foreach (var system in _systemElements[page])
        {
            var shown = system.Box.Bottom >= from && system.Box.Top <= to;
            if (shown != system.Shown)
            {
                system.Element.SetDisplayAttribute("display", shown ? CanvasSvgDisplay.Inline : CanvasSvgDisplay.None);
                system.Shown = shown;
            }
        }
    }

    private sealed class SystemElement(SvgForDirect2D.SystemBox box, CanvasSvgNamedElement element)
    {
        public SvgForDirect2D.SystemBox Box { get; } = box;

        public CanvasSvgNamedElement Element { get; } = element;

        public bool Shown { get; set; } = true;
    }

    private static List<SystemElement> SystemElements(CanvasSvgDocument doc, SvgForDirect2D.Page page) =>
        [.. (page.Systems ?? []).Select(box => Find(doc, SvgForDirect2D.SystemId(box.Index)) is { } e ? new SystemElement(box, e) : null).OfType<SystemElement>()];
}
