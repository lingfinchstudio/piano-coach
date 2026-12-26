namespace PianoCoach.Score;

/// <summary>
/// A section picked on the score (docs/ux.md Section): measures <paramref name="From"/>–<paramref name="To"/> starting
/// at the <paramref name="FromOccurrence"/>-th play of <paramref name="From"/>, in performance order (R8.10).
/// </summary>
public sealed record ScoreSection(int From, int To, int FromOccurrence = 1);

/// <summary>Which edge of the section on the score a press grabbed: none, the start (A) or the end (B) handle.</summary>
public enum SectionHandle
{
    None,
    Start,
    End,
}

/// <summary>
/// Turns taps, drags, shift-taps and A/B handle moves on drawn measures into sections that follow performance order
/// (spec/matching-rules.md R8.10). Measures are named by their written index (the drawn measure element, as in
/// <see cref="MeasurePlay.Index"/>); the plays are the score's played measures in performance order.
/// </summary>
public sealed class SectionPicker
{
    private readonly IReadOnlyList<MeasurePlay> _plays;

    public SectionPicker(IReadOnlyList<MeasurePlay> plays)
    {
        ArgumentNullException.ThrowIfNull(plays);
        _plays = plays;
    }

    /// <summary>The plays of written measure <paramref name="index"/> in performance order (several when repeats play it again).</summary>
    public IReadOnlyList<MeasurePlay> PlaysOf(int index) => [.. _plays.Where(p => p.Index == index)];

    /// <summary>
    /// A tap selects one measure: its first play, or the play with <paramref name="occurrence"/> picked from its menu. A
    /// volta ending is its own written measure, so a tap in it selects that ending's play.
    /// </summary>
    public ScoreSection? Tap(int index, int? occurrence = null)
    {
        var play = occurrence is { } o
            ? _plays.FirstOrDefault(p => p.Index == index && p.Occurrence == o)
            : _plays.FirstOrDefault(p => p.Index == index);
        return play is null ? null : new ScoreSection(play.Measure, play.Measure, play.Occurrence);
    }

    /// <summary>
    /// A drag from one written measure to another (either way): from the first play of the earlier one through the first
    /// play of the later one after it, so a drag across a repeat end runs through the repeat in performance order.
    /// </summary>
    public ScoreSection? Drag(int fromIndex, int toIndex)
    {
        var (a, b) = fromIndex <= toIndex ? (fromIndex, toIndex) : (toIndex, fromIndex);
        var p = First(a, 0);
        if (p < 0)
        {
            return null;
        }

        var q = First(b, p);
        if (q < 0)
        {
            // The later written measure only plays before the earlier one (a jump back): start at the earlier one's last
            // play before it instead.
            q = First(b, 0);
            p = q < 0 ? -1 : Last(a, q);
            if (p < 0)
            {
                return null;
            }
        }

        return Between(p, q);
    }

    /// <summary>
    /// A shift-tap extends the section to a measure: after its start it moves the end (like the B handle), before it it
    /// starts the section there and keeps the end. Without a section it is a tap.
    /// </summary>
    public ScoreSection? Extend(ScoreSection? current, int index)
    {
        if (current is null || Span(current) is not { } span)
        {
            return Tap(index);
        }

        return index >= _plays[span.First].Index ? MoveEnd(current, index) : Drag(index, _plays[span.Last].Index);
    }

    /// <summary>The A handle moved to written measure <paramref name="index"/>: the section starts there and keeps its end.</summary>
    public ScoreSection? MoveStart(ScoreSection current, int index)
    {
        ArgumentNullException.ThrowIfNull(current);
        return Span(current) is { } span ? Drag(index, _plays[span.Last].Index) : Tap(index);
    }

    /// <summary>
    /// The B handle moved to written measure <paramref name="index"/>: the section keeps its start (and its time through)
    /// and ends at the first play of that measure after it; a measure before the start becomes the new start.
    /// </summary>
    public ScoreSection? MoveEnd(ScoreSection current, int index)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (Span(current) is not { } span)
        {
            return Tap(index);
        }

        var q = First(index, span.First);
        return q >= 0 ? Between(span.First, q) : Drag(index, _plays[span.First].Index);
    }

    /// <summary>
    /// Where a section runs in the plays (R8.10): from the <see cref="ScoreSection.FromOccurrence"/>-th play of its start
    /// measure to the first play of its end measure at or after it; null when the score does not play it.
    /// </summary>
    public (int First, int Last)? Span(ScoreSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        var p = -1;
        for (var k = 0; k < _plays.Count && p < 0; k++)
        {
            if (_plays[k].Measure == section.From && _plays[k].Occurrence == section.FromOccurrence)
            {
                p = k;
            }
        }

        if (p < 0)
        {
            return null;
        }

        for (var k = p; k < _plays.Count; k++)
        {
            if (_plays[k].Measure == section.To)
            {
                return (p, k);
            }
        }

        return null;
    }

    /// <summary>The written measures a section plays, in performance order (each once), its first and its last.</summary>
    public (IReadOnlyList<int> Measures, int Start, int End)? Covered(ScoreSection section)
    {
        if (Span(section) is not { } span)
        {
            return null;
        }

        var measures = _plays.Skip(span.First).Take(span.Last - span.First + 1).Select(p => p.Index).Distinct().ToList();
        return (measures, _plays[span.First].Index, _plays[span.Last].Index);
    }

    private ScoreSection Between(int p, int q) => new(_plays[p].Measure, _plays[q].Measure, _plays[p].Occurrence);

    private int First(int index, int from)
    {
        for (var k = from; k < _plays.Count; k++)
        {
            if (_plays[k].Index == index)
            {
                return k;
            }
        }

        return -1;
    }

    private int Last(int index, int before)
    {
        for (var k = before; k >= 0; k--)
        {
            if (_plays[k].Index == index)
            {
                return k;
            }
        }

        return -1;
    }
}

/// <summary>
/// One pointer gesture selecting a section on the score: a press starts it (a tap, a shift-tap or a grabbed handle),
/// moves update its preview and the release gives the section to apply. Applying only on release keeps a drag from
/// starting a session for every measure it crosses.
/// </summary>
public sealed class SectionGesture
{
    private readonly SectionPicker _picker;
    private SectionHandle _handle;
    private ScoreSection? _before;
    private int _anchor;

    public SectionGesture(SectionPicker picker)
    {
        ArgumentNullException.ThrowIfNull(picker);
        _picker = picker;
    }

    /// <summary>True from a press to its release or cancel.</summary>
    public bool Active { get; private set; }

    /// <summary>The section the gesture would apply now; null for none.</summary>
    public ScoreSection? Preview { get; private set; }

    /// <summary>
    /// A press on written measure <paramref name="index"/>: on a handle of <paramref name="current"/> it moves that edge,
    /// with shift it extends the section, otherwise it selects the measure and anchors a drag there.
    /// </summary>
    public void Press(ScoreSection? current, int index, SectionHandle handle, bool shift)
    {
        Active = true;
        _before = current;
        _anchor = index;
        _handle = current is null ? SectionHandle.None : handle;
        if (_handle == SectionHandle.None && shift && current is not null)
        {
            Preview = _picker.Extend(current, index);
            _handle = SectionHandle.End; // dragging on after a shift-tap moves the end
            _before = Preview;
            return;
        }

        Preview = _handle switch
        {
            SectionHandle.Start => _picker.MoveStart(current!, index),
            SectionHandle.End => _picker.MoveEnd(current!, index),
            _ => _picker.Tap(index),
        };
    }

    /// <summary>The pointer is over written measure <paramref name="index"/>; returns whether the preview changed.</summary>
    public bool Move(int index)
    {
        if (!Active)
        {
            return false;
        }

        var next = _handle switch
        {
            SectionHandle.Start when _before is not null => _picker.MoveStart(_before, index),
            SectionHandle.End when _before is not null => _picker.MoveEnd(_before, index),
            _ => index == _anchor ? _picker.Tap(index) : _picker.Drag(_anchor, index),
        };
        if (next == Preview)
        {
            return false;
        }

        Preview = next;
        return true;
    }

    /// <summary>Ends the gesture and returns the section to apply (null when none could be picked).</summary>
    public ScoreSection? Release()
    {
        var picked = Preview;
        Cancel();
        return picked;
    }

    /// <summary>Ends the gesture without a section (the pointer was lost).</summary>
    public void Cancel()
    {
        Active = false;
        Preview = null;
        _before = null;
        _handle = SectionHandle.None;
    }
}
