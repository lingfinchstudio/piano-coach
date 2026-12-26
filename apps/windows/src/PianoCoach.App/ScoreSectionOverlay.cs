using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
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
/// draws the selected measures and the A/B handles, and turns pointer presses, moves and releases on its surface into
/// measure ids. The owner works out the section (<see cref="SectionGesture"/>) and shows it back with <see cref="Show"/>.
/// </summary>
internal sealed class ScoreSectionOverlay
{
    // How near (DIPs) a press must be to a handle's line to grab it.
    private const double HandleReach = 10;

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

    /// <summary>A right-click on a measure (its id and the point), to pick which time through it starts.</summary>
    public event Action<string, Point>? MenuRequested;

    /// <summary>The element the score is drawn on (where a measure's menu opens).</summary>
    public UIElement Surface => _surface;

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

        foreach (var line in new[] { StartLine(), EndLine() })
        {
            if (line is { } l)
            {
                ds.DrawLine((float)l.X, (float)l.Top, (float)l.X, (float)l.Bottom, accent, 3, RoundEnds);
                ds.FillCircle((float)l.X, (float)l.Top, 5, accent);
            }
        }
    }

    // The handles stand a little above and below the measure they mark.
    private HandleLine? StartLine() => _start is not null && _rectOf(_start) is { } r ? new HandleLine(r.Left, r.Top - 6, r.Bottom + 4) : null;

    private HandleLine? EndLine() => _end is not null && _rectOf(_end) is { } r ? new HandleLine(r.Right, r.Top - 6, r.Bottom + 4) : null;

    /// <summary>Starts a section gesture for a press the view did not take for itself; returns whether it did.</summary>
    public bool Press(PointerRoutedEventArgs e)
    {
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
