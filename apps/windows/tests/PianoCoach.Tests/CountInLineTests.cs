using PianoCoach.App;
using Xunit;

namespace PianoCoach.Tests;

/// <summary>The end of a wait-mode count-in clears its line in both languages (R4 on #472).</summary>
public sealed class CountInLineTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EndClearsTheCountInLine(bool chinese)
    {
        var line = new CountInLine(chinese);
        line.Show(1, 4);
        var last = line.Show(4, 4);

        Assert.Equal("", line.End(last));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EndKeepsAResultThatReplacedTheLine(bool chinese)
    {
        var line = new CountInLine(chinese);
        line.Show(2, 4);

        Assert.Equal("Too early", line.End("Too early"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EndWithoutACountInKeepsTheText(bool chinese)
    {
        var line = new CountInLine(chinese);
        var shown = line.Show(4, 4);
        line.End(shown);

        Assert.Equal(shown, line.End(shown));
    }
}
