using PianoCoach.App;
using Xunit;

namespace PianoCoach.Tests;

/// <summary>
/// The practice screen's mode label and piano input status (docs/ux.md Practice screen): the run under way decides the
/// mode, and a connected piano is not reported as sending notes until one has arrived.
/// </summary>
public sealed class PracticeStatusTests
{
    [Theory]
    [InlineData(false, false, true, false, false, PracticeModeKind.Wait)]
    [InlineData(true, false, false, true, false, PracticeModeKind.Tempo)]
    [InlineData(true, true, false, true, true, PracticeModeKind.Rhythm)]
    [InlineData(false, false, false, false, false, PracticeModeKind.Wait)]
    [InlineData(false, false, false, true, false, PracticeModeKind.Tempo)]
    [InlineData(false, false, false, true, true, PracticeModeKind.Rhythm)]
    public void TheModeIsTheRunUnderWayElseTheSelection(bool tempoRun, bool rhythmRun, bool waitSession, bool tempoSelected, bool rhythmSelected, PracticeModeKind expected)
    {
        Assert.Equal(expected, PracticeStatus.ModeOf(performing: false, tempoRun, rhythmRun, waitSession, tempoSelected, rhythmSelected));
    }

    [Fact]
    public void AChangedSelectionDoesNotRenameTheRunUnderWay()
    {
        // Mode applies next pass: a wait session keeps its name while Tempo is selected, and the other way round.
        Assert.Equal(PracticeModeKind.Wait, PracticeStatus.ModeOf(false, tempoRun: false, rhythmRun: false, waitSession: true, tempoSelected: true, rhythmSelected: false));
        Assert.Equal(PracticeModeKind.Tempo, PracticeStatus.ModeOf(false, tempoRun: true, rhythmRun: false, waitSession: false, tempoSelected: false, rhythmSelected: false));
    }

    [Fact]
    public void APerformanceHasNoModeLabel()
    {
        var mode = PracticeStatus.ModeOf(performing: true, tempoRun: true, rhythmRun: false, waitSession: false, tempoSelected: true, rhythmSelected: false);

        Assert.Equal(PracticeModeKind.None, mode);
        Assert.Equal("", PracticeStatus.ModeLabel(mode, chinese: false));
    }

    [Theory]
    [InlineData(PracticeModeKind.Wait, "等待模式", "Wait mode")]
    [InlineData(PracticeModeKind.Tempo, "跟拍模式", "Tempo mode")]
    [InlineData(PracticeModeKind.Rhythm, "只练节奏", "Rhythm only")]
    public void ModeLabelsInBothLanguages(PracticeModeKind mode, string zh, string en)
    {
        Assert.Equal(zh, PracticeStatus.ModeLabel(mode, chinese: true));
        Assert.Equal(en, PracticeStatus.ModeLabel(mode, chinese: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoInputStatusWithoutAPiano(bool chinese)
    {
        Assert.Null(PracticeStatus.InputText(connected: false, receivedNotes: 3, chinese));
        Assert.Equal(chinese ? "钢琴：未连接" : "Piano: not connected", PracticeStatus.PillName(null, 0, chinese));
    }

    [Fact]
    public void ConnectedIsNotReportedAsNotesReceived()
    {
        Assert.Equal("Connected · no notes received yet", PracticeStatus.InputText(connected: true, receivedNotes: 0, chinese: false));
        Assert.Equal("已连接 · 还没收到音符", PracticeStatus.InputText(connected: true, receivedNotes: 0, chinese: true));
        Assert.Equal("Piano: USB piano, Connected · no notes received yet", PracticeStatus.PillName("USB piano", 0, chinese: false));
    }

    [Fact]
    public void NotesReceivedOnceOneHasArrived()
    {
        Assert.Equal("Connected · notes received", PracticeStatus.InputText(connected: true, receivedNotes: 1, chinese: false));
        Assert.Equal("已连接 · 收到音符", PracticeStatus.InputText(connected: true, receivedNotes: 12, chinese: true));
        Assert.Equal("钢琴：USB piano，已连接 · 收到音符", PracticeStatus.PillName("USB piano", 5, chinese: true));
    }

    [Theory]
    [InlineData(false, false, "The score waits until you play each note.")]
    [InlineData(true, false, "After a count-in the score moves at the tempo; timing is graded.")]
    [InlineData(true, true, "Rhythm only: tempo mode graded on timing alone.")]
    public void TheModeHintSaysWhatTheModeDoes(bool tempo, bool rhythm, string expected)
    {
        Assert.Equal(expected, PracticeStatus.ModeHint(tempo, rhythm, chinese: false));
        Assert.NotEqual("", PracticeStatus.ModeHint(tempo, rhythm, chinese: true));
    }

    [Theory]
    [InlineData(500, TopBarFit.Full)]
    [InlineData(400, TopBarFit.NoDeviceName)]
    [InlineData(290, TopBarFit.NoProfileName)]
    [InlineData(200, TopBarFit.NoResumeLabel)]
    [InlineData(150, TopBarFit.DotOnly)]
    [InlineData(10, TopBarFit.DotOnly)]
    public void TheTopBarDropsTextsOnlyUntilItFits(double available, TopBarFit expected)
    {
        double[] widths = [480, 380, 290, 200, 120];

        Assert.Equal(expected, PracticeStatus.FirstFit(available, widths));
    }
}
