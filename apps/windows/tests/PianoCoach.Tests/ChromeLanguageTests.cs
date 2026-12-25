using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PianoCoach.App;

namespace PianoCoach.Tests;

/// <summary>
/// One-language chrome (docs/ux.md Language): every chrome string lives in <see cref="Strings"/> in Chinese and
/// English, each language without the other's script; no other XAML label or C# string literal carries Chinese.
/// Piece titles and composers come from data, not these strings.
/// </summary>
public partial class ChromeLanguageTests
{
    private static readonly string AppDir = Path.Combine(
        Path.GetDirectoryName(FixtureTests.FixturesDir)!, "apps", "windows", "src", "PianoCoach.App");

    /// <summary>Content examples rather than labels: the import form's Chinese-title placeholder.</summary>
    private static readonly HashSet<string> Content = ["小星星"];

    /// <summary>Names, formats and keys that stay Latin in Chinese text.</summary>
    private static readonly HashSet<string> LatinInChinese =
    [
        "Piano", "Coach", "MIDI", "MusicXML", "musicxml", "mxl", "xml", "PDF", "PNG", "JPG", "TIFF", "MB",
        "Audiveris", "MuseScore", "mlh", "Esc", "Space", "Ctrl", "Shift", "Insert", "Delete", "N", "R", "D", "H", "Z", "Y", "S",
    ];

    /// <summary>XAML attributes that show text.</summary>
    private static readonly HashSet<string> LabelAttributes =
    [
        "Text", "Content", "Header", "PlaceholderText", "ToolTipService.ToolTip", "OnContent", "OffContent", "AutomationProperties.Name",
    ];

    [Fact]
    public void EveryStringHasBothLanguagesWithTheSamePlaceholders()
    {
        var broken = Strings.Table
            .Where(e => e.Value.Zh.Length == 0 || e.Value.En.Length == 0
                || !Placeholders(e.Value.Zh).SetEquals(Placeholders(e.Value.En)))
            .Select(e => e.Key)
            .ToList();
        Assert.Empty(broken);
    }

    [Fact]
    public void EnglishStringsHaveNoChinese()
    {
        var mixed = Strings.Table.Where(e => HasChinese(e.Value.En)).Select(e => $"{e.Key}: {e.Value.En}").ToList();
        Assert.Empty(mixed);
    }

    [Fact]
    public void ChineseStringsHaveNoEnglishWords()
    {
        var mixed = Strings.Table
            .Where(e => LatinWord().Matches(PlaceholderPattern().Replace(e.Value.Zh, ""))
                .Any(m => !LatinInChinese.Contains(m.Value)))
            .Select(e => $"{e.Key}: {e.Value.Zh}")
            .ToList();
        Assert.Empty(mixed);
    }

    [Theory]
    [InlineData(null, "zh-CN", true)]
    [InlineData(null, "zh-TW", true)]
    [InlineData(null, "en-US", false)]
    [InlineData(null, "de-DE", false)]
    [InlineData("en", "zh-CN", false)]
    [InlineData("zh", "en-US", true)]
    public void LanguageComesFromTheUiCultureUnlessPinned(string? pinned, string culture, bool chinese) =>
        Assert.Equal(chinese, Strings.IsChinese(pinned, new System.Globalization.CultureInfo(culture)));

    [Fact]
    public void XamlLabelsComeFromTheStringTable()
    {
        var literal = Directory.EnumerateFiles(AppDir, "*.xaml")
            .SelectMany(file => XDocument.Load(file).Descendants()
                .SelectMany(e => e.Attributes()
                    .Where(a => LabelAttributes.Contains(a.Name.LocalName) && LatinWord().IsMatch(a.Value)
                        && !a.Value.StartsWith('{') && a.Value != "Piano Coach")
                    .Select(a => $"{Path.GetFileName(file)}: {a.Name.LocalName}=\"{a.Value}\"")))
            .ToList();
        Assert.Empty(literal);
    }

    [Fact]
    public void KeysUsedInXamlAndCodeExist()
    {
        var unknown = Directory.EnumerateFiles(AppDir, "*.xaml").Concat(Directory.EnumerateFiles(AppDir, "*.cs"))
            .SelectMany(file => KeyUse().Matches(File.ReadAllText(file)).Select(m => m.Groups["key"].Value))
            .Where(key => !Strings.Table.ContainsKey(key))
            .ToList();
        Assert.Empty(unknown);
    }

    [Fact]
    public void NoChineseOutsideTheStringTable()
    {
        var xaml = Directory.EnumerateFiles(AppDir, "*.xaml")
            .SelectMany(file => XDocument.Load(file).Descendants()
                .SelectMany(e => e.Attributes().Select(a => a.Value)
                    .Concat(e.Nodes().OfType<XText>().Select(t => t.Value)))
                .Select(text => $"{Path.GetFileName(file)}: {text.Trim()}"));
        var code = Directory.EnumerateFiles(AppDir, "*.cs")
            .Where(file => Path.GetFileName(file) != "Strings.cs")
            .SelectMany(file => StringLiterals(File.ReadAllText(file))
                .Where(literal => !Content.Contains(literal))
                .Select(literal => $"{Path.GetFileName(file)}: {literal}"));

        var chinese = xaml.Concat(code).Where(HasChinese).ToList();
        Assert.Empty(chinese);
    }

    [Fact]
    public void CheckFindsLiteralsAndIgnoresComments()
    {
        const string code = "// 曲库 comment\n/* 设置 */ var a = \"Library\"; var b = $\"最佳 {x} Best\"; var c = '\"';";
        Assert.Equal(["Library", "最佳 {x} Best"], StringLiterals(code));
    }

    private static HashSet<string> Placeholders(string text) =>
        PlaceholderPattern().Matches(text).Select(m => m.Groups["index"].Value).ToHashSet();

    private static bool HasChinese(string text) => ChineseCharacter().IsMatch(text);

    /// <summary>The contents of regular, verbatim and interpolated string literals, skipping comments and char literals.</summary>
    private static List<string> StringLiterals(string code)
    {
        var literals = new List<string>();
        var i = 0;
        while (i < code.Length)
        {
            if (code[i] == '/' && i + 1 < code.Length && code[i + 1] == '/')
            {
                i = code.IndexOf('\n', i) is var end and >= 0 ? end : code.Length;
            }
            else if (code[i] == '/' && i + 1 < code.Length && code[i + 1] == '*')
            {
                i = code.IndexOf("*/", i + 2, StringComparison.Ordinal) is var end and >= 0 ? end + 2 : code.Length;
            }
            else if (code[i] == '\'')
            {
                i = SkipCharLiteral(code, i);
            }
            else if (code[i] == '"')
            {
                var verbatim = i > 0 && code[i - 1] == '@' || i > 1 && code[i - 2] == '@';
                i = ReadString(code, i + 1, verbatim, literals);
            }
            else
            {
                i++;
            }
        }

        return literals;
    }

    private static int SkipCharLiteral(string code, int start)
    {
        var i = start + 1;
        while (i < code.Length && code[i] != '\'')
        {
            i += code[i] == '\\' ? 2 : 1;
        }

        return i + 1;
    }

    private static int ReadString(string code, int i, bool verbatim, List<string> literals)
    {
        var text = new StringBuilder();
        while (i < code.Length)
        {
            if (!verbatim && code[i] == '\\')
            {
                text.Append(code, i, Math.Min(2, code.Length - i));
                i += 2;
            }
            else if (code[i] == '"' && verbatim && i + 1 < code.Length && code[i + 1] == '"')
            {
                text.Append('"');
                i += 2;
            }
            else if (code[i] == '"' || !verbatim && code[i] == '\n')
            {
                break;
            }
            else
            {
                text.Append(code[i++]);
            }
        }

        literals.Add(text.ToString());
        return i + 1;
    }

    [GeneratedRegex(@"\p{IsCJKUnifiedIdeographs}")]
    private static partial Regex ChineseCharacter();

    [GeneratedRegex("[A-Za-z]+")]
    private static partial Regex LatinWord();

    [GeneratedRegex(@"\{(?<index>\d+)(?:[:,][^}]*)?\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"(?:Strings\.(?:Get|Format)\(""|\{local:L Key=)(?<key>\w+)")]
    private static partial Regex KeyUse();
}
