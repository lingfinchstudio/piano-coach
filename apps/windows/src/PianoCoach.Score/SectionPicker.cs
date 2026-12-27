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

        return index >= _plays[span.First].Index ? MoveEnd(current, index) : MoveStart(current, index);
    }

    /// <summary>
    /// The A handle moved to written measure <paramref name="index"/>: the section keeps its end (the same play of it)
    /// and starts at the earliest play of that measure from which the section still ends there, so inside a repeat it
    /// takes the play in the span (m. 2 of 1.2–3.2 is 2.2) and before the span it runs through any repeat, as a drag
    /// does. On its own measure the handle changes nothing, so a later time through
    /// (<see cref="ScoreSection.FromOccurrence"/>) is kept.
    /// </summary>
    public ScoreSection? MoveStart(ScoreSection current, int index)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (Span(current) is not { } span)
        {
            return Tap(index);
        }

        if (index == _plays[span.First].Index)
        {
            return current;
        }

        var p = StartFor(index, span.Last);
        return p >= 0 ? Between(p, span.Last) : Drag(index, _plays[span.Last].Index);
    }

    /// <summary>
    /// The B handle moved to written measure <paramref name="index"/>: the section keeps its start (and its time through)
    /// and ends at the first play of that measure after it; a measure before the start becomes the new start (as the A
    /// handle would move there) and the old start's play the end. On its own measure the handle changes nothing.
    /// </summary>
    public ScoreSection? MoveEnd(ScoreSection current, int index)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (Span(current) is not { } span)
        {
            return Tap(index);
        }

        if (index == _plays[span.Last].Index)
        {
            return current;
        }

        var q = First(index, span.First);
        if (q >= 0)
        {
            return Between(span.First, q);
        }

        var p = StartFor(index, span.First);
        return p >= 0 ? Between(p, span.First) : Drag(index, _plays[span.First].Index);
    }

    // The earliest play of written measure `index`, at or before play `end`, from which a section ends at that play:
    // no other play of the end's measure comes between them (a section ends at the first play of its last measure).
    private int StartFor(int index, int end)
    {
        var last = _plays[end].Measure;
        var earliest = -1;
        for (var k = end; k >= 0; k--)
        {
            if (k < end && _plays[k].Measure == last)
            {
                break;
            }

            if (_plays[k].Index == index)
            {
                earliest = k;
            }
        }

        return earliest;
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

        // A grabbed handle changes nothing until it moves to another measure (the press may land just outside its own).
        Preview = _handle == SectionHandle.None ? _picker.Tap(index) : current;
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
            SectionHandle.Start when _before is not null => _picker.Covered(_before) is { } c && index == c.Start ? _before : _picker.MoveStart(_before, index),
            SectionHandle.End when _before is not null => _picker.Covered(_before) is { } c && index == c.End ? _before : _picker.MoveEnd(_before, index),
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

/// <summary>What a touch tap on the score waits for next (docs/ux.md Section: tap A, then tap B).</summary>
public enum SectionTapNext
{
    /// <summary>A tap selects a measure.</summary>
    None,

    /// <summary>A measure was just tapped: a tap on another measure ends the section there.</summary>
    End,

    /// <summary>The A handle was tapped: the next tap moves it.</summary>
    MoveStart,

    /// <summary>The B handle was tapped: the next tap moves it.</summary>
    MoveEnd,
}

/// <summary>
/// Touch taps on the score, where a drag scrolls (docs/ux.md Section): tap a measure to select it, then tap another to end
/// the section there (tap A, then tap B); tap the A or B handle, then tap a measure to move it. Each waiting state holds
/// only while the section is still the one it was made for, so a change from anywhere else (the popover, ×, a mouse)
/// ends it.
/// </summary>
public sealed class SectionTaps
{
    private readonly SectionPicker _picker;
    private SectionTapNext _next;
    private ScoreSection? _for;

    public SectionTaps(SectionPicker picker)
    {
        ArgumentNullException.ThrowIfNull(picker);
        _picker = picker;
    }

    /// <summary>What the next tap does while the section is <paramref name="current"/>.</summary>
    public SectionTapNext Next(ScoreSection? current) => current is not null && current == _for ? _next : SectionTapNext.None;

    /// <summary>
    /// A tap on written measure <paramref name="index"/> (on <paramref name="handle"/> of the section, or none): returns
    /// the section to apply, or null when the tap only picked up a handle or selects nothing.
    /// </summary>
    public ScoreSection? Tap(ScoreSection? current, int index, SectionHandle handle)
    {
        var next = Next(current);
        _next = SectionTapNext.None;
        _for = null;
        if (current is not null && handle != SectionHandle.None && next == SectionTapNext.None)
        {
            _next = handle == SectionHandle.Start ? SectionTapNext.MoveStart : SectionTapNext.MoveEnd;
            _for = current;
            return null;
        }

        switch (next)
        {
            case SectionTapNext.MoveStart:
                return _picker.MoveStart(current!, index);
            case SectionTapNext.MoveEnd:
                return _picker.MoveEnd(current!, index);
            case SectionTapNext.End when _picker.Covered(current!) is { } c && index != c.Start:
                return _picker.Extend(current, index);
        }

        var picked = _picker.Tap(index);
        if (picked is not null)
        {
            _next = SectionTapNext.End;
            _for = picked;
        }

        return picked;
    }

    /// <summary>Forgets a waiting tap (a mouse gesture, another score).</summary>
    public void Reset()
    {
        _next = SectionTapNext.None;
        _for = null;
    }
}
