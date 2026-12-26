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
