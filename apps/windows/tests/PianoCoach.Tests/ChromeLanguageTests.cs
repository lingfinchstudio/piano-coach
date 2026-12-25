using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PianoCoach.Tests;

/// <summary>
/// One-language chrome (docs/ux.md Language): no label in the app's XAML or C# string literals pairs Chinese with
/// English, and no chrome label is Chinese-only. Piece titles and composers come from data, not these literals.
/// </summary>
public partial class ChromeLanguageTests
{
    private static readonly string AppDir = Path.Combine(
        Path.GetDirectoryName(FixtureTests.FixturesDir)!, "apps", "windows", "src", "PianoCoach.App");

    /// <summary>Content examples rather than labels: the import form's Chinese-title placeholder.</summary>
    private static readonly HashSet<string> Content = ["小星星"];

    [Fact]
    public void XamlLabelsAreInOneLanguage()
    {
        var labels = Directory.EnumerateFiles(AppDir, "*.xaml")
            .SelectMany(file => XDocument.Load(file).Descendants()
                .SelectMany(e => e.Attributes().Select(a => a.Value)
                    .Concat(e.Nodes().OfType<XText>().Select(t => t.Value)))
                .Select(text => $"{Path.GetFileName(file)}: {text.Trim()}"));

        var chinese = labels.Where(HasChinese).ToList();
        Assert.Empty(chinese);
    }

    [Fact]
    public void CodeLabelsAreInOneLanguage()
    {
        var labels = Directory.EnumerateFiles(AppDir, "*.cs")
            .SelectMany(file => StringLiterals(File.ReadAllText(file))
                .Where(literal => !Content.Contains(literal))
                .Select(literal => $"{Path.GetFileName(file)}: {literal}"));

        var chinese = labels.Where(HasChinese).ToList();
        Assert.Empty(chinese);
    }

    [Fact]
    public void CheckFindsTwoLanguageLabelsAndIgnoresComments()
    {
        const string code = "// 曲库 comment\n/* 设置 */ var a = \"Library\"; var b = $\"最佳 {x} Best\"; var c = '\"';";
        Assert.Equal(["Library", "最佳 {x} Best"], StringLiterals(code));
    }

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
}
