using PianoCoach.Practice;
using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>Section on the score (docs/ux.md Section, UX-2): taps, drags, shift-taps and handles in performance order (R8.10).</summary>
public class SectionPickerTests
{
    private static readonly string Dir = Path.Combine(FixtureTests.FixturesDir, "complex", "scores");
    private static readonly Dictionary<string, PerformanceScore> Cache = [];

    private static PerformanceScore Load(string name)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(name, out var score))
            {
                score = PerformanceScore.TryParse(File.ReadAllText(Path.Combine(Dir, name + ".musicxml")))
                    ?? throw new InvalidDataException(name);
                Cache[name] = score;
            }

            return score;
        }
    }

    private static SectionPicker Picker(string name) => new(Load(name).Measures);

    // The written measure (drawn element) numbered `number`: the one its first play is of.
    private static int Written(string name, int number) => Load(name).Measures.First(m => m.Measure == number).Index;

    // The measures (number.time) a section plays when practised: Section.Select over the score's events, one per run.
    private static string Practised(string name, ScoreSection section)
    {
        var events = Load(name).Events(Hands.Both)
            .Select(e => new PracticeEvent(e.Measure, e.Beat, e.Pitches, e.Quarter, e.Occurrence, e.Graces, e.Ornaments, e.Arpeggio))
            .ToList();
        var runs = new List<string>();
        foreach (var e in new Section(section.From, section.To, section.FromOccurrence).Select(events))
        {
            var key = $"{e.Measure}.{e.Occurrence}";
            if (runs.Count == 0 || runs[^1] != key)
            {
                runs.Add(key);
            }
        }

        return string.Join(' ', runs);
    }

    [Fact]
    public void DragSelectsTheMeasuresAndPractisesThem()
    {
        var picker = Picker("fur-elise");
        var section = picker.Drag(Written("fur-elise", 9), Written("fur-elise", 12));
        Assert.Equal(new ScoreSection(9, 12, 1), section);
        Assert.Equal("9.1 10.1 11.1 12.1", Practised("fur-elise", section!));
        Assert.Equal(section, picker.Drag(Written("fur-elise", 12), Written("fur-elise", 9)));
    }

    [Fact]
    public void ARepeatPassageIsSelectedInPerformanceOrder()
    {
        var section = Picker("synthetic-nested-repeats").Drag(Written("synthetic-nested-repeats", 1), Written("synthetic-nested-repeats", 4));
        Assert.Equal(new ScoreSection(1, 4, 1), section);
        Assert.Equal("1.1 2.1 3.1 2.2 3.2 4.1", Practised("synthetic-nested-repeats", section!));
    }

    [Fact]
    public void ATapInAVoltaEndingSelectsThatEnding()
    {
        Assert.Equal(new ScoreSection(3, 3, 1), Picker("synthetic-ds-coda").Tap(Written("synthetic-ds-coda", 3)));
        var second = Picker("synthetic-nested-repeats").Tap(Written("synthetic-nested-repeats", 5));
        Assert.Equal(new ScoreSection(5, 5, 1), second);
        Assert.Equal("5.1", Practised("synthetic-nested-repeats", second!));
        Assert.Equal("4.1", Practised("synthetic-nested-repeats", Picker("synthetic-nested-repeats").Tap(Written("synthetic-nested-repeats", 4))!));
    }

    [Fact]
    public void ATapSelectsTheFirstTimeUnlessAnotherIsPicked()
    {
        var picker = Picker("synthetic-ds-coda");
        var m1 = Written("synthetic-ds-coda", 1);
        Assert.Equal(new ScoreSection(1, 1, 1), picker.Tap(m1));
        Assert.Equal(new ScoreSection(1, 1, 2), picker.Tap(m1, 2));
        Assert.Equal("1.2", Practised("synthetic-ds-coda", picker.Tap(m1, 2)!));
        Assert.Equal([1, 2, 3], picker.PlaysOf(m1).Select(p => p.Occurrence));
        Assert.Null(picker.Tap(m1, 4));
    }

    [Fact]
    public void ADragAcrossARepeatEndRunsThroughTheRepeat()
    {
        var ds = Picker("synthetic-ds-coda").Drag(Written("synthetic-ds-coda", 1), Written("synthetic-ds-coda", 3));
        Assert.Equal(new ScoreSection(1, 3, 1), ds);
        Assert.Equal("1.1 2.1 1.2 3.1", Practised("synthetic-ds-coda", ds!));

        var nested = Picker("synthetic-nested-repeats").Drag(Written("synthetic-nested-repeats", 2), Written("synthetic-nested-repeats", 4));
        Assert.Equal(new ScoreSection(2, 4, 1), nested);
        Assert.Equal("2.1 3.1 2.2 3.2 4.1", Practised("synthetic-nested-repeats", nested!));
    }

    [Fact]
    public void CoveredNamesEveryDrawnMeasureOnceWithTheEnds()
    {
        var picker = Picker("synthetic-ds-coda");
        var covered = picker.Covered(new ScoreSection(1, 3, 1));
        Assert.NotNull(covered);
        Assert.Equal([0, 1, 2], covered.Value.Measures);
        Assert.Equal(0, covered.Value.Start);
        Assert.Equal(2, covered.Value.End);
        Assert.Null(picker.Covered(new ScoreSection(1, 3, 9)));
    }

    [Fact]
    public void ShiftTapExtendsTheEndOrTheStart()
    {
        var picker = Picker("fur-elise");
        var current = new ScoreSection(9, 12);
        Assert.Equal(new ScoreSection(9, 14, 1), picker.Extend(current, Written("fur-elise", 14)));
        Assert.Equal(new ScoreSection(5, 12, 1), picker.Extend(current, Written("fur-elise", 5)));
        Assert.Equal(new ScoreSection(5, 5, 1), picker.Extend(null, Written("fur-elise", 5)));
    }

    [Fact]
    public void HandlesMoveOneEdgeAndKeepTheTimeThrough()
    {
        var picker = Picker("synthetic-ds-coda");
        var later = new ScoreSection(1, 1, 2);
        var moved = picker.MoveEnd(later, Written("synthetic-ds-coda", 4));
        Assert.Equal(new ScoreSection(1, 4, 2), moved);
        Assert.Equal("1.2 3.1 4.1", Practised("synthetic-ds-coda", moved!));
        Assert.Equal(new ScoreSection(2, 4, 1), picker.MoveStart(moved!, Written("synthetic-ds-coda", 2)));

        var fur = Picker("fur-elise");
        Assert.Equal(new ScoreSection(10, 12, 1), fur.MoveStart(new ScoreSection(9, 12), Written("fur-elise", 10)));
        Assert.Equal(new ScoreSection(5, 9, 1), fur.MoveEnd(new ScoreSection(9, 12), Written("fur-elise", 5)));
    }

    // M0 R1 on #478: a handle that has not moved keeps its time through; a moved one stays inside the span.
    [Fact]
    public void AStartHandleOnALaterTimeKeepsItUnlessMovedAndStaysInsideTheSpan()
    {
        var picker = Picker("fur-elise");
        var later = new ScoreSection(1, 3, 2);
        Assert.Equal("1.2 2.2 3.2", Practised("fur-elise", later));
        Assert.Equal(later, picker.MoveStart(later, Written("fur-elise", 1)));
        var moved = picker.MoveStart(later, Written("fur-elise", 2));
        Assert.Equal(new ScoreSection(2, 3, 2), moved);
        Assert.Equal("2.2 3.2", Practised("fur-elise", moved!));

        // A section ending in the repeat: A moved to m. 1 starts on the play before the kept end (1.2, not 1.1).
        var across = new ScoreSection(7, 2, 1);
        Assert.Equal("7.1 8.1 0.2 1.2 2.2", Practised("fur-elise", across));
        var start = picker.MoveStart(across, Written("fur-elise", 1));
        Assert.Equal(new ScoreSection(1, 2, 2), start);
        Assert.Equal("1.2 2.2", Practised("fur-elise", start!));

        var gesture = new SectionGesture(picker);
        gesture.Press(later, Written("fur-elise", 1), SectionHandle.Start, shift: false);
        Assert.Equal(later, gesture.Preview);
        Assert.Equal(later, gesture.Release());
        gesture.Press(later, Written("fur-elise", 1), SectionHandle.Start, shift: false);
        gesture.Move(Written("fur-elise", 2));
        Assert.Equal(new ScoreSection(2, 3, 2), gesture.Release());
        // Moved away and back to its own measure: unchanged.
        gesture.Press(later, Written("fur-elise", 1), SectionHandle.Start, shift: false);
        gesture.Move(Written("fur-elise", 2));
        gesture.Move(Written("fur-elise", 1));
        Assert.Equal(later, gesture.Release());
    }

    [Fact]
    public void AnEndHandleOnALaterTimeKeepsItUnlessMovedAndStaysAfterTheStart()
    {
        var picker = Picker("fur-elise");
        var later = new ScoreSection(1, 3, 2);
        Assert.Equal(later, picker.MoveEnd(later, Written("fur-elise", 3)));
        var shorter = picker.MoveEnd(later, Written("fur-elise", 2));
        Assert.Equal(new ScoreSection(1, 2, 2), shorter);
        Assert.Equal("1.2 2.2", Practised("fur-elise", shorter!));
        var longer = picker.MoveEnd(later, Written("fur-elise", 5));
        Assert.Equal(new ScoreSection(1, 5, 2), longer);
        Assert.Equal("1.2 2.2 3.2 4.2 5.2", Practised("fur-elise", longer!));

        // B moved before the start: the old start's play becomes the end, the new start its play before it.
        var flipped = picker.MoveEnd(new ScoreSection(3, 5, 2), Written("fur-elise", 2));
        Assert.Equal(new ScoreSection(2, 3, 2), flipped);
        Assert.Equal("2.2 3.2", Practised("fur-elise", flipped!));

        var gesture = new SectionGesture(picker);
        gesture.Press(later, Written("fur-elise", 3), SectionHandle.End, shift: false);
        Assert.Equal(later, gesture.Release());
        gesture.Press(later, Written("fur-elise", 3), SectionHandle.End, shift: false);
        gesture.Move(Written("fur-elise", 2));
        Assert.Equal(new ScoreSection(1, 2, 2), gesture.Release());
    }

    [Fact]
    public void TouchTapsSelectAThenBAndMoveATappedHandle()
    {
        var picker = Picker("fur-elise");
        var taps = new SectionTaps(picker);
        var m13 = taps.Tap(null, Written("fur-elise", 13), SectionHandle.None);
        Assert.Equal(new ScoreSection(13, 13, 1), m13);
        Assert.Equal(SectionTapNext.End, taps.Next(m13));
        // Near m. 13's own B line the next tap still ends the section (it is not a handle tap yet).
        var range = taps.Tap(m13, Written("fur-elise", 15), SectionHandle.End);
        Assert.Equal(new ScoreSection(13, 15, 1), range);
        Assert.Equal(SectionTapNext.None, taps.Next(range));

        // Tap B, then where it goes.
        Assert.Null(taps.Tap(range, Written("fur-elise", 15), SectionHandle.End));
        Assert.Equal(SectionTapNext.MoveEnd, taps.Next(range));
        var end = taps.Tap(range, Written("fur-elise", 17), SectionHandle.None);
        Assert.Equal(new ScoreSection(13, 17, 1), end);

        // Tap A, then where it goes; a later time through is kept on its own measure.
        var later = new ScoreSection(1, 3, 2);
        Assert.Null(taps.Tap(later, Written("fur-elise", 1), SectionHandle.Start));
        Assert.Equal(SectionTapNext.MoveStart, taps.Next(later));
        Assert.Equal(new ScoreSection(2, 3, 2), taps.Tap(later, Written("fur-elise", 2), SectionHandle.None));

        // A tap before the anchored measure starts the section there; a waiting tap ends when the section changes.
        var nine = taps.Tap(null, Written("fur-elise", 12), SectionHandle.None);
        Assert.Equal(new ScoreSection(9, 12, 1), taps.Tap(nine, Written("fur-elise", 9), SectionHandle.None));
        taps.Tap(null, Written("fur-elise", 12), SectionHandle.None);
        Assert.Equal(SectionTapNext.None, taps.Next(new ScoreSection(4, 4, 1)));
        Assert.Equal(new ScoreSection(6, 6, 1), taps.Tap(new ScoreSection(4, 4, 1), Written("fur-elise", 6), SectionHandle.None));
        taps.Reset();
        Assert.Equal(SectionTapNext.None, taps.Next(new ScoreSection(6, 6, 1)));
    }

    private static readonly SvgForDirect2D.Page Heads = new(
        "<svg/>",
        1000,
        1400,
        Heads: [new("n1", 0.20, 0.10), new("n2", 0.20, 0.11), new("n3", 0.40, 0.10)]);

    [Fact]
    public void ADirectTapOnANoteheadPicksTheNoteAndAwayFromItTheMeasure()
    {
        // Drawn 1000 wide (reach 15) and 1400 high.
        Assert.Equal(15, MeasureHit.NoteReach(1000));
        Assert.Equal(10, MeasureHit.NoteReach(300));
        Assert.Equal("n1", MeasureHit.NoteAt(Heads, 0.20, 0.10, 1000, 1400));
        Assert.Equal("n2", MeasureHit.NoteAt(Heads, 0.20, 0.11, 1000, 1400)); // a chord: the head tapped
        Assert.Equal("n3", MeasureHit.NoteAt(Heads, 0.41, 0.10, 1000, 1400)); // 10 px off: still on it
        Assert.Null(MeasureHit.NoteAt(Heads, 0.42, 0.10, 1000, 1400)); // 20 px off: the measure's
        Assert.Null(MeasureHit.NoteAt(Heads, 0.30, 0.10, 1000, 1400));
        Assert.Null(MeasureHit.NoteAt(Heads with { Heads = null }, 0.20, 0.10, 1000, 1400));
    }

    [Fact]
    public void RealVerovioNoteheadsArePickedByADirectTap()
    {
        if (!VerovioTests.Init.Value)
        {
            return;
        }

        using var tk = new VerovioToolkit(Path.Combine(VerovioTests.Dir!, "data"));
        var page = ScoreDocument.Render(tk, File.ReadAllText(Path.Combine(Dir, "fur-elise.musicxml")), 1000)[0];
        const double width = 1000;
        var height = width * page.Height / page.Width;
        var heads = page.Heads!;
        Assert.NotEmpty(heads);
        foreach (var head in heads)
        {
            // On the head, or a little off it (a third of the reach): that head, or one drawn on the same spot.
            foreach (var dx in new[] { 0, MeasureHit.NoteReach(width) / 3 })
            {
                var id = MeasureHit.NoteAt(page, head.X + (dx / width), head.Y, width, height);
                Assert.NotNull(id);
                var picked = heads.First(h => h.Id == id);
                Assert.True(dx > 0 || (picked.X == head.X && picked.Y == head.Y), $"{head.Id} picked {id}");
            }
        }
    }
    [Fact]
    public void APickupMeasureCanBeTapped()
    {
        var section = Picker("synthetic-single-staff").Tap(Written("synthetic-single-staff", 0));
        Assert.Equal(new ScoreSection(0, 0, 1), section);
        Assert.Equal("0.1", Practised("synthetic-single-staff", section!));
    }

    [Fact]
    public void AGestureDragsAPreviewAndAppliesItOnRelease()
    {
        var gesture = new SectionGesture(Picker("fur-elise"));
        gesture.Press(null, Written("fur-elise", 9), SectionHandle.None, shift: false);
        Assert.True(gesture.Active);
        Assert.Equal(new ScoreSection(9, 9, 1), gesture.Preview);
        Assert.True(gesture.Move(Written("fur-elise", 10)));
        Assert.True(gesture.Move(Written("fur-elise", 12)));
        Assert.False(gesture.Move(Written("fur-elise", 12)));
        Assert.Equal(new ScoreSection(9, 12, 1), gesture.Release());
        Assert.False(gesture.Active);
        Assert.Null(gesture.Preview);
    }

    [Fact]
    public void AGestureOnAHandleOrWithShiftMovesAnEdge()
    {
        var gesture = new SectionGesture(Picker("fur-elise"));
        var current = new ScoreSection(9, 12);
        gesture.Press(current, Written("fur-elise", 12), SectionHandle.End, shift: false);
        gesture.Move(Written("fur-elise", 15));
        Assert.Equal(new ScoreSection(9, 15, 1), gesture.Release());

        gesture.Press(current, Written("fur-elise", 9), SectionHandle.Start, shift: false);
        gesture.Move(Written("fur-elise", 7));
        Assert.Equal(new ScoreSection(7, 12, 1), gesture.Release());

        gesture.Press(current, Written("fur-elise", 14), SectionHandle.None, shift: true);
        Assert.Equal(new ScoreSection(9, 14, 1), gesture.Preview);
        gesture.Move(Written("fur-elise", 16));
        Assert.Equal(new ScoreSection(9, 16, 1), gesture.Release());

        // A handle without a section is a plain tap.
        gesture.Press(null, Written("fur-elise", 3), SectionHandle.End, shift: false);
        Assert.Equal(new ScoreSection(3, 3, 1), gesture.Release());
    }

    [Fact]
    public void ACancelledGestureAppliesNothing()
    {
        var gesture = new SectionGesture(Picker("fur-elise"));
        gesture.Press(null, Written("fur-elise", 9), SectionHandle.None, shift: false);
        gesture.Cancel();
        Assert.False(gesture.Active);
        Assert.False(gesture.Move(Written("fur-elise", 10)));
        Assert.Null(gesture.Release());
    }

    private static readonly SvgForDirect2D.Page TwoSystems = new(
        "<svg/>",
        1000,
        1400,
        [
            new("m1", 0, 0.10, 0.10, 0.50, 0.20),
            new("m2", 0, 0.50, 0.10, 0.90, 0.20),
            new("m3", 1, 0.10, 0.40, 0.90, 0.50),
        ],
        Systems: [new(0, 0.05, 0.25, 0.10, 0.20), new(1, 0.35, 0.55, 0.40, 0.50)]);

    [Fact]
    public void AMeasureIsFoundInsideItsSystemBand()
    {
        Assert.Equal("m1", MeasureHit.At(TwoSystems, 0.3, 0.15, nearest: false)?.Id);
        Assert.Equal("m2", MeasureHit.At(TwoSystems, 0.6, 0.06, nearest: false)?.Id); // above the staff, inside the band
        Assert.Equal("m3", MeasureHit.At(TwoSystems, 0.6, 0.45, nearest: false)?.Id);
        Assert.Null(MeasureHit.At(TwoSystems, 0.6, 0.30, nearest: false)); // between systems
        Assert.Null(MeasureHit.At(TwoSystems, 0.95, 0.15, nearest: false)); // right of the last measure
        Assert.Null(MeasureHit.At(TwoSystems with { Measures = [] }, 0.3, 0.15, nearest: true));
    }

    [Fact]
    public void ADragTakesTheNearestMeasure()
    {
        Assert.Equal("m2", MeasureHit.At(TwoSystems, 0.95, 0.15, nearest: true)?.Id);
        Assert.Equal("m1", MeasureHit.At(TwoSystems, 0.02, 0.15, nearest: true)?.Id);
        Assert.Equal("m1", MeasureHit.At(TwoSystems, 0.3, 0.28, nearest: true)?.Id);
        Assert.Equal("m3", MeasureHit.At(TwoSystems, 0.3, 0.32, nearest: true)?.Id);
        Assert.Equal("m3", MeasureHit.At(TwoSystems, 0.3, 0.99, nearest: true)?.Id);
    }

    [Fact]
    public void HandlesAreGrabbedNearTheirLines()
    {
        var a = new HandleLine(100, 50, 90);
        var b = new HandleLine(300, 150, 190);
        Assert.Equal(SectionHandle.Start, MeasureHit.HandleAt(104, 70, a, b, 10));
        Assert.Equal(SectionHandle.End, MeasureHit.HandleAt(295, 195, a, b, 10));
        Assert.Equal(SectionHandle.None, MeasureHit.HandleAt(200, 70, a, b, 10));
        Assert.Equal(SectionHandle.None, MeasureHit.HandleAt(100, 120, a, b, 10)); // below the start line
        Assert.Equal(SectionHandle.None, MeasureHit.HandleAt(100, 70, null, null, 10));
        // A one-measure section's lines are close: the nearer wins.
        Assert.Equal(SectionHandle.End, MeasureHit.HandleAt(108, 70, a, new HandleLine(110, 50, 90), 10));
    }
}
