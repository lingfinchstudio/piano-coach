using System.Numerics;
using Microsoft.Graphics.Canvas.Svg;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Score;
using Windows.Foundation;

namespace PianoCoach.App;

/// <summary>
/// The piece detail page's score preview (docs/ux.md Navigation): the first systems of the loaded score, laid out by
/// Verovio for the control's width (slightly smaller than the practice score), on the same paper as the practice score.
/// </summary>
public sealed partial class ScorePreview : UserControl
{
    private readonly CanvasControl _canvas = new() { ClearColor = ScoreTheme.Current.Paper.ToColor() };
    private ScorePalette _palette = ScoreTheme.Current;
    private readonly TextBlock _unavailable = new()
    {
        Text = Strings.Get("ScorePreviewUnavailable"),
        Margin = new Microsoft.UI.Xaml.Thickness(0, 8, 0, 8),
        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
        Visibility = Microsoft.UI.Xaml.Visibility.Collapsed,
    };
    private SvgForDirect2D.Page? _page;
    private CanvasSvgDocument? _document;
    private double _top;
    private double _bottom = 1;
    private Func<int, Task<IReadOnlyList<SvgForDirect2D.Page>>>? _render;
    private int _generation;
    private int _laidOutWidth;
    private bool _failed;
    private string? _failure;

    // The preview's glyphs are this fraction of the practice score's at 100 %.
    private const double Zoom = 0.8;

    /// <summary>How many layouts the preview has asked for (perf diagnostics).</summary>
    public int Layouts { get; private set; }

    /// <summary>How many systems are shown.</summary>
    public int Systems { get; set; } = 2;

    public ScorePreview()
    {
        var content = new Grid();
        content.Children.Add(_canvas);
        content.Children.Add(_unavailable);
        Content = content;
        _canvas.Draw += OnDraw;
        Section = new ScoreSectionOverlay(_canvas, HitMeasure, MeasureRect, _ => _canvas.Invalidate());
        _canvas.PointerPressed += (_, e) => e.Handled = Section.Press(e);
        _canvas.Tapped += (_, e) => e.Handled = Section.Tap(e);
        _canvas.Holding += (_, e) => e.Handled = Section.Hold(e);
        _canvas.CreateResources += (_, _) => _document = null;
        SizeChanged += (_, _) => { UpdateHeight(); _ = LayOutAsync(); };
        Loaded += (_, _) =>
        {
            ScoreTheme.Changed += OnPaletteChanged;
            FollowPalette();
        };
        Unloaded += (_, _) => ScoreTheme.Changed -= OnPaletteChanged;
        SetPage(null);
    }

    private void OnPaletteChanged(object? sender, ScorePalette previous) => FollowPalette();

    // A live theme switch: the paper and the ink (the page is parsed again with it) in the new palette.
    private void FollowPalette()
    {
        if (ScoreTheme.Current == _palette)
        {
            return;
        }

        _palette = ScoreTheme.Current;
        _canvas.ClearColor = _palette.Paper.ToColor();
        _document = null;
        _canvas.Invalidate();
    }

    /// <summary>
    /// Previews a loaded score: <paramref name="render"/> lays it out at a Verovio page width; null shows nothing (the
    /// piece is still loading).
    /// </summary>
    public void SetScore(Func<int, Task<IReadOnlyList<SvgForDirect2D.Page>>>? render)
    {
        _render = render;
        _laidOutWidth = 0;
        _failed = false;
        _failure = null;
        _generation++;
        SetPage(null);
        _ = LayOutAsync();
    }

    private async Task LayOutAsync()
    {
        if (_render is not { } render || ActualWidth <= 1)
        {
            return;
        }

        var width = ScoreDocument.PageWidthFor(ActualWidth / Zoom);
        if (Math.Abs(width - _laidOutWidth) < 40)
        {
            return;
        }

        _laidOutWidth = width;
        Layouts++;
        var generation = ++_generation;
        try
        {
            var pages = await render(width);
            if (generation == _generation)
            {
                if (pages.Count > 0)
                {
                    _failed = false;
                    _failure = null;
                    SetPage(pages[0]);
                }
                else
                {
                    Fail(Strings.Get("NScoreNoPages"));
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or ObjectDisposedException)
        {
            // The preview is optional: a score that cannot be laid out again says so instead of drawing.
            if (generation == _generation)
            {
                Fail(ex.Message);
            }
        }
    }

    private void Fail(string reason)
    {
        _failed = true;
        _failure = reason;
        _unavailable.Text = Strings.Format("ScorePreviewUnavailableWhy", reason);
        SetPage(null);
        RenderFailed?.Invoke(this, reason);
    }

    /// <summary>Raised with the reason when the preview cannot be laid out; the preview then says it is unavailable.</summary>
    public event EventHandler<string>? RenderFailed;

    /// <summary>True while a score is set but its preview has not been drawn yet.</summary>
    public bool IsLoading => _render is not null && _page is null && !_failed;

    /// <summary>Shows the start of <paramref name="page"/>, or nothing.</summary>
    private void SetPage(SvgForDirect2D.Page? page)
    {
        _page = page;
        _document = null;
        _top = 0;
        _bottom = 1;
        var shown = 0;
        if (page?.Systems is { Count: > 0 } systems)
        {
            var first = systems.OrderBy(s => s.Top).Take(Math.Max(1, Systems)).ToList();
            _top = Math.Max(0, first[0].Top - 0.01);
            _bottom = Math.Min(1, first[^1].Bottom + 0.01);
            shown = first.Count;
        }

        // Only the measures of the systems shown can be picked.
        _shown = page is null ? null : page with
        {
            Measures = [.. (page.Measures ?? []).Where(m => m.Top >= _top && m.Bottom <= _bottom)],
        };

        AutomationProperties.SetName(this, page is not null ? Strings.Format("NPreviewSystems", shown > 0 ? shown : 1)
            : _failed ? Strings.Format("NPreviewUnavailable", _failure) : Strings.Get("NPreviewLoading"));
        _unavailable.Visibility = page is null && _failed ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        _canvas.Visibility = page is null ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
        UpdateHeight();
        _canvas.Invalidate();
        PageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised when the preview is drawn, cleared or fails.</summary>
    public event EventHandler? PageChanged;

    private void UpdateHeight()
    {
        if (_page is not { Width: > 0 } page || ActualWidth <= 1)
        {
            _canvas.Height = 0;
            return;
        }

        _canvas.Height = Math.Ceiling(ActualWidth / page.Width * page.Height * (_bottom - _top));
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_page is not { Width: > 0 } page)
        {
            return;
        }

        _document ??= CanvasSvgDocument.LoadFromXml(sender, SvgForDirect2D.WithInk(page.Svg, _palette.Ink.Hex));
        var scale = (float)(sender.ActualWidth / page.Width);
        var ds = args.DrawingSession;
        Section.Draw(ds, _palette.Accent.ToColor());
        ds.Transform = Matrix3x2.CreateTranslation(0, (float)(-_top * page.Height)) * Matrix3x2.CreateScale(scale);
        ds.DrawSvg(_document, new Size(page.Width, page.Height));
        ds.Transform = Matrix3x2.Identity;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private SvgForDirect2D.Page? _shown;

    /// <summary>The section drawn on the preview and its pointer gestures (docs/ux.md Section: the same on the piece page).</summary>
    internal ScoreSectionOverlay Section { get; }

    private double PageScale => _page is { Width: > 0 } page ? _canvas.ActualWidth / page.Width : 0;

    private string? HitMeasure(Point point, bool nearest)
    {
        if (_shown is not { } page || PageScale <= 0)
        {
            return null;
        }

        var x = point.X / (page.Width * PageScale);
        var y = (point.Y / (page.Height * PageScale)) + _top;
        return MeasureHit.At(page, x, y, nearest)?.Id;
    }

    private Rect? MeasureRect(string id)
    {
        if (_shown is not { } page || PageScale <= 0 || page.Measures?.FirstOrDefault(m => m.Id == id) is not { } box)
        {
            return null;
        }

        var w = page.Width * PageScale;
        var h = page.Height * PageScale;
        return new Rect(box.Left * w, (box.Top - _top) * h, (box.Right - box.Left) * w, (box.Bottom - box.Top) * h);
    }
}
