using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using PianoCoach.Score;
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace PianoCoach.App;

/// <summary>A press on a drawn measure that starts selecting a section: which measure, which handle it grabbed, with Shift held or not.</summary>
public sealed record SectionPress(string MeasureId, SectionHandle Handle, bool Shift);

/// <summary>
/// The section on a drawn score (docs/ux.md Section, UX-2), shared by the practice score and the piece page's preview:
/// draws the selected measures and the A/B handles, and turns mouse and pen presses, moves and releases, and touch taps
/// and holds, on its surface into measure ids. A touch press is left to the scroller, so touch still scrolls the score. The owner works out the section (<see cref="SectionGesture"/>) and shows it back with <see cref="Show"/>.
/// </summary>
internal sealed class ScoreSectionOverlay
{
    // How near (DIPs) a press must be to a handle's line to grab it; a finger gets more room.
    private const double HandleReach = 10;
    private const double TouchHandleReach = 20;

    private static readonly CanvasStrokeStyle RoundEnds = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };

    private readonly UIElement _surface;
    private readonly Func<Point, bool, string?> _hit;
    private readonly Func<string, Rect?> _rectOf;
    private readonly Action<IEnumerable<string>> _invalidate;
    private HashSet<string> _ids = [];
    private string? _start;
    private string? _end;
    private bool _active;
    private string? _last;
    private SectionHandle _armed;

    /// <param name="surface">The element the score is drawn on; points are in its coordinates.</param>
    /// <param name="hit">The measure id at a point (the nearest one when asked, during a drag); null for none.</param>
    /// <param name="rectOf">Where a measure is drawn on the surface; null when it is not drawn.</param>
    /// <param name="invalidate">Redraws these measures.</param>
    public ScoreSectionOverlay(UIElement surface, Func<Point, bool, string?> hit, Func<string, Rect?> rectOf, Action<IEnumerable<string>> invalidate)
    {
        _surface = surface;
        _hit = hit;
        _rectOf = rectOf;
        _invalidate = invalidate;
        surface.PointerMoved += OnMoved;
        surface.PointerReleased += OnReleased;
        surface.PointerCaptureLost += OnLost;
        surface.PointerCanceled += OnLost;
    }

    /// <summary>A left press (a tap or the start of a drag) on a measure or a handle.</summary>
    public event Action<SectionPress>? Pressed;

    /// <summary>A drag moved over another measure (its id).</summary>
    public event Action<string>? Moved;

    /// <summary>The press ended: the section shown is the one to apply.</summary>
    public event Action? Released;

    /// <summary>The press was lost (for example to scrolling): nothing is applied.</summary>
    public event Action? Cancelled;

    /// <summary>A touch tap on a measure or a handle (tap A then tap B; tap a handle then where it goes).</summary>
    public event Action<SectionPress>? Tapped;

    /// <summary>A right-click or a touch hold on a measure (its id and the point), to pick which time through it starts.</summary>
    public event Action<string, Point>? MenuRequested;

    /// <summary>The element the score is drawn on (where a measure's menu opens).</summary>
    public UIElement Surface => _surface;

    /// <summary>The handle a touch tap picked up, drawn heavier until the next tap moves it.</summary>
    public SectionHandle Armed
    {
        get => _armed;
        set
        {
            if (_armed != value)
            {
                _armed = value;
                _invalidate(new[] { _start, _end }.OfType<string>());
            }
        }
    }

    /// <summary>The measures drawn as the section.</summary>
    public IReadOnlyCollection<string> Ids => _ids;

    /// <summary>Shows <paramref name="ids"/> as the section, its A handle on <paramref name="start"/> and its B handle on <paramref name="end"/>.</summary>
    public void Show(IEnumerable<string> ids, string? start, string? end)
    {
        var next = ids.ToHashSet();
        if (next.SetEquals(_ids) && start == _start && end == _end)
        {
            return;
        }

        var changed = new HashSet<string>(_ids);
        changed.SymmetricExceptWith(next);
        foreach (var edge in new[] { _start, _end, start, end })
        {
            if (edge is not null)
            {
                changed.Add(edge);
            }
        }

        _ids = next;
        _start = start;
        _end = end;
        _invalidate(changed);
    }

    /// <summary>Draws the section's measures and handles (before the score, so the notes stay on top).</summary>
    public void Draw(CanvasDrawingSession ds, Color accent)
    {
        var fill = Color.FromArgb(0x1C, accent.R, accent.G, accent.B);
        foreach (var id in _ids)
        {
            if (_rectOf(id) is { } r)
            {
                ds.FillRectangle(r, fill);
            }
        }

        foreach (var (line, handle) in new[] { (StartLine(), SectionHandle.Start), (EndLine(), SectionHandle.End) })
        {
            if (line is { } l)
            {
                var armed = handle == _armed;
                ds.DrawLine((float)l.X, (float)l.Top, (float)l.X, (float)l.Bottom, accent, armed ? 6 : 3, RoundEnds);
                ds.FillCircle((float)l.X, (float)l.Top, armed ? 8 : 5, accent);
            }
        }
    }

    // The handles stand a little above and below the measure they mark.
    /// <summary>The A (start) handle's line on the surface, for the view's UI-test state; null without a section.</summary>
    internal HandleLine? StartLine() => _start is not null && _rectOf(_start) is { } r ? new HandleLine(r.Left, r.Top - 6, r.Bottom + 4) : null;

    /// <summary>The B (end) handle's line on the surface; null without a section.</summary>
    internal HandleLine? EndLine() => _end is not null && _rectOf(_end) is { } r ? new HandleLine(r.Right, r.Top - 6, r.Bottom + 4) : null;

    /// <summary>Starts a section gesture for a press the view did not take for itself; returns whether it did.</summary>
    public bool Press(PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            return false; // the scroller may pan; a tap or a hold arrives as its own event
        }

        var point = e.GetCurrentPoint(_surface);
        if (point.Properties.IsRightButtonPressed)
        {
            if (_hit(point.Position, false) is { } menu)
            {
                MenuRequested?.Invoke(menu, point.Position);
                return true;
            }

            return false;
        }

        if (!point.Properties.IsLeftButtonPressed)
        {
            return false;
        }

        var handle = MeasureHit.HandleAt(point.Position.X, point.Position.Y, StartLine(), EndLine(), HandleReach);
        if (_hit(point.Position, handle != SectionHandle.None) is not { } id)
        {
            return false;
        }

        _surface.CapturePointer(e.Pointer);
        _active = true;
        _last = id;
        var shift = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0;
        Pressed?.Invoke(new SectionPress(id, handle, shift));
        return true;
    }

    /// <summary>A touch tap the view did not take for itself: the measure or handle tapped; returns whether it was one.</summary>
    public bool Tap(TappedRoutedEventArgs e)
    {
        if (e.PointerDeviceType != PointerDeviceType.Touch)
        {
            return false; // mouse and pen select on the press
        }

        var at = e.GetPosition(_surface);
        var handle = MeasureHit.HandleAt(at.X, at.Y, StartLine(), EndLine(), TouchHandleReach);
        if (_hit(at, handle != SectionHandle.None) is not { } id)
        {
            return false;
        }

        Tapped?.Invoke(new SectionPress(id, handle, false));
        return true;
    }

    /// <summary>A touch hold on a measure: its menu, as a right-click; returns whether it was one.</summary>
    public bool Hold(HoldingRoutedEventArgs e)
    {
        if (e.HoldingState != HoldingState.Started || e.PointerDeviceType != PointerDeviceType.Touch)
        {
            return false;
        }

        var at = e.GetPosition(_surface);
        if (_hit(at, false) is not { } id)
        {
            return false;
        }

        MenuRequested?.Invoke(id, at);
        return true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_active)
        {
            return;
        }

        if (_hit(e.GetCurrentPoint(_surface).Position, true) is { } id && id != _last)
        {
            _last = id;
            Moved?.Invoke(id);
        }

        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        _surface.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
        // The release point ends the drag even if no move reached it.
        if (_hit(e.GetCurrentPoint(_surface).Position, true) is { } id && id != _last)
        {
            _last = id;
            Moved?.Invoke(id);
        }

        Released?.Invoke();
    }

    private void OnLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        Cancelled?.Invoke();
    }
}
