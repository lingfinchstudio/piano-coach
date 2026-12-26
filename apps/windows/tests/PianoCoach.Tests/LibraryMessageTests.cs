using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using PianoCoach.App;
using PianoCoach.Input;
using PianoCoach.Practice;
using PianoCoach.Score;

namespace PianoCoach.Tests;

/// <summary>
/// The libraries write their messages in English; <see cref="Strings.Message(string?, bool)"/> shows the ones the app
/// passes on in Chinese (R2 on #472). The messages come from the real producers, so a reworded producer fails here.
/// </summary>
public partial class LibraryMessageTests
{
    private static readonly HashSet<string> LatinInChinese =
    [
        "Piano", "Coach", "MIDI", "MusicXML", "musicxml", "mxl", "xml", "MB", "Audiveris", "MuseScore", "Python", "Windows",
        "ATT", "Java", "OCR", "PDF", "dpi",
    ];

    public static TheoryData<string> Produced()
    {
        var messages = new TheoryData<string>
        {
            BleMidiOutCheck.Problem(success: false, reachable: false, null, paired: true)!,
            BleMidiOutCheck.Problem(success: false, reachable: true, BleMidiOutCheck.InsufficientAuthentication, paired: false)!,
            BleMidiOutCheck.Problem(success: false, reachable: true, BleMidiOutCheck.InsufficientEncryption, paired: true)!,
            BleMidiOutCheck.Problem(success: false, reachable: true, 0x0E, paired: true)!,
            BleMidiOutCheck.Problem(success: false, reachable: true, null, paired: true, "AccessDenied")!,
            OmrRunner.PythonHint,
            ExternalEditors.MuseScoreHint,
            ExternalEditors.AudiverisHint,
            "2 of 4 staves have no notes.",
            "Audiveris recognised no measures.",
            "No time signature was recognised.",
            "The page has 6 staves, but only 2 measure(s) were recognised.",
            "Audiveris found 3 systems on the page, but only 1 measure(s) were recognised.",
            "The recognition script stopped (exit code 1) with \"py -3\": Traceback",
            "The recognition script stopped (exit code 2) with \"python\".",
            "The file was not found: C:\\scores\\a.png",
            "Audiveris reads .png, .pdf files, not .gif.",
            "Audiveris did not finish within 600 seconds and was stopped.",
            "Audiveris could not read the score: too few staves",
            "Audiveris produced no MusicXML: empty book",
            "The file is not valid MusicXML: bad root",
            "The score has 3,000 measures; Piano Coach opens scores of up to 2,000.",
        };
        foreach (var reason in Enum.GetValues<ImportFailure>())
        {
            messages.Add(new ScoreImportException(reason).Message);
        }

        foreach (var type in typeof(PendingWrite).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(PendingWrite)) && !t.IsAbstract))
        {
            var busy = type.GetProperty("Busy", BindingFlags.Instance | BindingFlags.NonPublic)!;
            messages.Add((string)busy.GetValue(RuntimeHelpers.GetUninitializedObject(type))!);
        }

        return messages;
    }

    [Theory]
    [MemberData(nameof(Produced))]
    public void ALibraryMessageIsShownInTheAppLanguage(string message)
    {
        var chinese = Strings.Message(message, chinese: true);

        Assert.NotEqual(message, chinese);
        Assert.Matches(@"\p{IsCJKUnifiedIdeographs}", chinese);
        Assert.Equal(message, Strings.Message(message, chinese: false));
    }

    [Fact]
    public void AMessageKeepsItsDetailInChinese()
    {
        Assert.Equal("它拒绝了测试用的 MIDI 写入（ATT 错误 0x0E）",
            Strings.Message(BleMidiOutCheck.Problem(success: false, reachable: true, 0x0E, paired: true), chinese: true));
        Assert.Equal("无法打开它的 MIDI 输出“FP-10”（可能有其他应用正在使用）",
            Strings.Message("its MIDI out \"FP-10\" could not be opened (another app may be using it)", chinese: true));
        Assert.Equal("无法打开它的 MIDI 输出“FP-10”（Access is denied.）",
            Strings.Message("its MIDI out \"FP-10\" could not be opened (Access is denied.)", chinese: true));
        Assert.Equal("4 行谱表中有 2 行没有音符。",
            Strings.Message("2 of 4 staves have no notes.", chinese: true));
    }

    [Fact]
    public async Task AMissingRecognitionScriptIsShownInChinese()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"no-omr-{Guid.NewGuid():N}.py");
        var result = await OmrRunner.RunAsync(missing, "page.png", Path.GetTempPath());

        Assert.Equal(OmrResult.WrapperFailed, result.Code);
        Assert.StartsWith("找不到识别脚本：", Strings.Message(result.Message, chinese: true), StringComparison.Ordinal);
    }

    [Fact]
    public void OtherTextIsShownAsItIs()
    {
        Assert.Equal("Access is denied.", Strings.Message("Access is denied.", chinese: true));
        Assert.Equal("", Strings.Message(null, chinese: true));
    }

    [Fact]
    public void ALostPianoIsReportedInTheAppLanguage()
    {
        var zh = new LossNoticeText(Strings.Get("NLossGone", true), Strings.Get("NLossDemo", true), Strings.Get("NLossUnconfirmed", true), Strings.Get("NLossContinue", true));
        var en = new LossNoticeText(Strings.Get("NLossGone", false), Strings.Get("NLossDemo", false), Strings.Get("NLossUnconfirmed", false), Strings.Get("NLossContinue", false));

        Assert.Equal(LossNoticeText.English, en);
        var notice = PianoOut.LossNotice("FP-10", demoStopped: true, closed: null, zh);
        Assert.Equal("FP-10 已断开连接。钢琴上的示范已停止。选择设备并按“连接”继续。屏幕键盘仍可使用。", notice);
    }

    [Fact]
    public void EveryTemplateHasBothLanguagesWithTheSameHolesAndNoEnglishInChinese()
    {
        var broken = Strings.Messages
            .Where(m => !Holes(m.Zh).SetEquals(Holes(m.En)) || m.En.Any(c => c >= 0x4E00 && c <= 0x9FFF)
                || LatinWord().Matches(Hole().Replace(m.Zh, "")).Any(w => !LatinInChinese.Contains(w.Value)))
            .Select(m => m.En)
            .ToList();
        Assert.Empty(broken);
    }

    [Fact]
    public void EveryTemplateIsReachable()
    {
        // Filling each template's holes must give back its own Chinese, so no earlier template shadows it.
        var shadowed = Strings.Messages
            .Where(m =>
            {
                var sample = Hole().Replace(m.En, h => $"x{h.Groups[1].Value}");
                return Strings.Message(sample, chinese: true) != Hole().Replace(m.Zh, h => $"x{h.Groups[1].Value}");
            })
            .Select(m => m.En)
            .ToList();
        Assert.Empty(shadowed);
    }

    private static HashSet<string> Holes(string text) => Hole().Matches(text).Select(m => m.Value).ToHashSet();

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Hole();

    [GeneratedRegex("[A-Za-z]+")]
    private static partial Regex LatinWord();
}
