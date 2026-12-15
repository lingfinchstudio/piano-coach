using PianoCoach.Practice;

namespace PianoCoach.Tests;

public class DrillEndTests
{
    [Fact]
    public void AFailedIntervalsReadShowsOnlyOnTheEndOfAnIntervalsSet()
    {
        Assert.Equal(new DrillEndControls(ReadNotice: true, AgainEnabled: false), DrillEnd.Of(intervals: true, intervalSetOpen: false, intervalReadFailed: true, intervalsLoaded: false));
        Assert.Equal(new DrillEndControls(ReadNotice: false, AgainEnabled: false), DrillEnd.Of(intervals: true, intervalSetOpen: true, intervalReadFailed: true, intervalsLoaded: false));
        Assert.Equal(new DrillEndControls(ReadNotice: false, AgainEnabled: false), DrillEnd.Of(intervals: true, intervalSetOpen: false, intervalReadFailed: false, intervalsLoaded: false));
        Assert.Equal(new DrillEndControls(ReadNotice: false, AgainEnabled: true), DrillEnd.Of(intervals: true, intervalSetOpen: false, intervalReadFailed: false, intervalsLoaded: true));
    }

    // M0 #385 R1: after an Intervals and chords set, its sets fail to read; note reading, finding keys or Play it back is
    // then played to its end: its Again stays on and the intervals notice never shows.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherDrillKindNeverTakesTheIntervalsReadState(bool intervalSetOpen)
    {
        var end = DrillEnd.Of(intervals: false, intervalSetOpen, intervalReadFailed: true, intervalsLoaded: false);

        Assert.False(end.ReadNotice);
        Assert.True(end.AgainEnabled);
    }
}
