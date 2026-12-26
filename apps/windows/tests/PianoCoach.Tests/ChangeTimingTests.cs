using PianoCoach.Practice;

namespace PianoCoach.Tests;

/// <summary>
/// docs/ux.md "When changes apply" (UX-1, M0 #112 R1, R11.5, R12.6, R13.5, R14.7): a plain wait session takes the goal at
/// once and hands, section, tempo and mode from the next pass; a ladder, chunks or hands in turn take every change at the next
/// start; the metronome at the next start (a running ladder: its next count-in).
/// </summary>
public class ChangeTimingTests
{
    [Theory]
    [InlineData(PracticeSetting.Goal)]
    [InlineData(PracticeSetting.Hands)]
    [InlineData(PracticeSetting.Section)]
    [InlineData(PracticeSetting.Tempo)]
    [InlineData(PracticeSetting.Mode)]
    [InlineData(PracticeSetting.PractiseKind)]
    [InlineData(PracticeSetting.Metronome)]
    public void WithNoPracticeRunningEveryChangeAppliesNow(PracticeSetting setting)
    {
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(setting, RunKind.None, midPass: false, begun: false));
    }

    [Theory]
    [InlineData(PracticeSetting.Hands)]
    [InlineData(PracticeSetting.Section)]
    [InlineData(PracticeSetting.Tempo)]
    [InlineData(PracticeSetting.Mode)]
    public void PlainWaitSessionTakesHandsSectionTempoAndModeFromTheNextPass(PracticeSetting setting)
    {
        Assert.Equal(ChangeApplies.NextPass, ChangeTiming.When(setting, RunKind.Wait, midPass: true, begun: true));
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(setting, RunKind.Wait, midPass: false, begun: true));
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(setting, RunKind.Wait, midPass: false, begun: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlainWaitSessionTakesTheGoalAtOnce(bool midPass)
    {
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(PracticeSetting.Goal, RunKind.Wait, midPass, begun: true));
    }

    [Theory]
    [InlineData(PracticeSetting.Hands)]
    [InlineData(PracticeSetting.Section)]
    [InlineData(PracticeSetting.Tempo)]
    [InlineData(PracticeSetting.Mode)]
    public void PlainTempoRunKeepsItsSettingsUntilTheNextRun(PracticeSetting setting)
    {
        Assert.Equal(ChangeApplies.NextPass, ChangeTiming.When(setting, RunKind.Tempo, midPass: true, begun: true));
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(setting, RunKind.Tempo, midPass: false, begun: false));
    }

    [Theory]
    [InlineData(RunKind.Ladder, PracticeSetting.Hands)]
    [InlineData(RunKind.Ladder, PracticeSetting.Section)]
    [InlineData(RunKind.Ladder, PracticeSetting.Tempo)]
    [InlineData(RunKind.Ladder, PracticeSetting.PractiseKind)]
    [InlineData(RunKind.Chunks, PracticeSetting.Goal)]
    [InlineData(RunKind.Chunks, PracticeSetting.Hands)]
    [InlineData(RunKind.Chunks, PracticeSetting.Section)]
    [InlineData(RunKind.Chunks, PracticeSetting.Tempo)]
    [InlineData(RunKind.Chunks, PracticeSetting.PractiseKind)]
    [InlineData(RunKind.HandsInTurn, PracticeSetting.Goal)]
    [InlineData(RunKind.HandsInTurn, PracticeSetting.Section)]
    [InlineData(RunKind.HandsInTurn, PracticeSetting.Tempo)]
    [InlineData(RunKind.HandsInTurn, PracticeSetting.PractiseKind)]
    public void LadderChunksAndHandsInTurnTakeChangesAtTheNextStart(RunKind run, PracticeSetting setting)
    {
        Assert.Equal(ChangeApplies.NextStart, ChangeTiming.When(setting, run, midPass: true, begun: true));
        Assert.Equal(ChangeApplies.NextStart, ChangeTiming.When(setting, run, midPass: false, begun: true));
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(setting, run, midPass: false, begun: false));
    }

    [Theory]
    [InlineData(RunKind.Wait)]
    [InlineData(RunKind.Tempo)]
    [InlineData(RunKind.Chunks)]
    [InlineData(RunKind.HandsInTurn)]
    public void MetronomeAppliesAtTheNextStart(RunKind run)
    {
        Assert.Equal(ChangeApplies.NextStart, ChangeTiming.When(PracticeSetting.Metronome, run, midPass: true, begun: true));
        Assert.Equal(ChangeApplies.NextStart, ChangeTiming.When(PracticeSetting.Metronome, run, midPass: false, begun: true));
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(PracticeSetting.Metronome, run, midPass: false, begun: false));
    }

    [Fact]
    public void MetronomeInARunningLadderAppliesAtItsNextCountIn()
    {
        Assert.Equal(ChangeApplies.NextPass, ChangeTiming.When(PracticeSetting.Metronome, RunKind.Ladder, midPass: true, begun: true));
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(PracticeSetting.Metronome, RunKind.Ladder, midPass: false, begun: false));
    }

    [Theory]
    [InlineData(RunKind.Wait)]
    [InlineData(RunKind.Tempo)]
    public void TurningOnALadderChunksOrHandsInTurnWaitsForTheNextStartOnceBegun(RunKind run)
    {
        Assert.Equal(ChangeApplies.NextStart, ChangeTiming.When(PracticeSetting.PractiseKind, run, midPass: false, begun: true));
        Assert.Equal(ChangeApplies.Now, ChangeTiming.When(PracticeSetting.PractiseKind, run, midPass: false, begun: false));
    }

    [Fact]
    public void APassUnderWayCountsAsBegun()
    {
        Assert.Equal(ChangeApplies.NextStart, ChangeTiming.When(PracticeSetting.Hands, RunKind.Chunks, midPass: true, begun: false));
    }

    [Fact]
    public void TheNextStartOutweighsTheNextPass()
    {
        Assert.Equal(ChangeApplies.NextPass, ChangeTiming.Later(null, ChangeApplies.NextPass));
        Assert.Equal(ChangeApplies.NextStart, ChangeTiming.Later(ChangeApplies.NextPass, ChangeApplies.NextStart));
        Assert.Equal(ChangeApplies.NextStart, ChangeTiming.Later(ChangeApplies.NextStart, ChangeApplies.NextPass));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ChangeApplies.NextPass)]
    [InlineData(ChangeApplies.NextStart)]
    public void PlainWaitGoalChangesInPlaceAndKeepsTheWaitingChange(ChangeApplies? pending)
    {
        Assert.Equal(
            new ChangeDecision(ChangeAction.GoalInPlace, pending),
            ChangeTiming.Decide(PracticeSetting.Goal, RunKind.Wait, midPass: true, begun: true, pending));
    }

    [Fact]
    public void AChangeThatWouldApplyAtOnceJoinsTheOneWaiting()
    {
        Assert.Equal(
            new ChangeDecision(ChangeAction.SetUpAgain, null),
            ChangeTiming.Decide(PracticeSetting.Hands, RunKind.Wait, midPass: false, begun: true, pending: null));
        Assert.Equal(
            new ChangeDecision(ChangeAction.Wait, ChangeApplies.NextPass),
            ChangeTiming.Decide(PracticeSetting.Hands, RunKind.Wait, midPass: false, begun: true, ChangeApplies.NextPass));
        Assert.Equal(
            new ChangeDecision(ChangeAction.SetUpAgain, null),
            ChangeTiming.Decide(PracticeSetting.Goal, RunKind.None, midPass: false, begun: false, ChangeApplies.NextPass));
        Assert.Equal(
            new ChangeDecision(ChangeAction.Wait, ChangeApplies.NextStart),
            ChangeTiming.Decide(PracticeSetting.Goal, RunKind.Chunks, midPass: true, begun: true, ChangeApplies.NextPass));
    }

    /// <summary>
    /// M0 review of #476 R1: a hands change mid-pass waits for the next pass; a goal change in More then still applies
    /// to the pass under way, which keeps its place and streak, and the pass ends against the new goal.
    /// </summary>
    [Fact]
    public void AGoalChangeAfterAWaitingHandsChangeAppliesToThePassUnderWay()
    {
        PracticeEvent[] events = [new(1, 1, [60]), new(1, 2, [62])];
        var session = new PracticeSession(events, goal: 3);
        session.Play(60, 0);
        session.Play(62, 1); // pass 1 clean: streak 1
        session.Play(60, 2); // pass 2 under way

        var hands = ChangeTiming.Decide(PracticeSetting.Hands, RunKind.Wait, session.PassStarted, begun: true, pending: null);
        Assert.Equal(new ChangeDecision(ChangeAction.Wait, ChangeApplies.NextPass), hands);

        var goal = ChangeTiming.Decide(PracticeSetting.Goal, RunKind.Wait, session.PassStarted, begun: true, hands.Pending);
        Assert.Equal(new ChangeDecision(ChangeAction.GoalInPlace, ChangeApplies.NextPass), goal);
        session.SetGoal(2);

        Assert.Equal(1, session.CurrentIndex);
        Assert.Equal(2, session.Pass);
        Assert.Equal(1, session.Streak);
        Assert.Equal(GradeResult.GoalReached, session.Play(62, 3)); // the new goal of 2 is met by this pass
        Assert.Equal(2, session.Streak);
    }
}
