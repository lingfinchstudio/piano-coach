using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PianoCoach.App;
using PianoCoach.Practice;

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
        "Audiveris", "MuseScore", "mlh", "Esc", "Space", "Ctrl", "Shift", "Insert", "Delete", "N", "R", "D", "H", "Z", "Y", "S", "T", "M",
        "USB", "dpi", "Windows", "Verovio", "Python", "BPM", "ms", "C",
    ];

    /// <summary>
    /// Names in the About screen's Chinese text: components, file names, formats and licences, and the sample author.
    /// Removed before the words are checked, so each is allowed only as the whole name.
    /// </summary>
    private static readonly string[] NamesInChinese =
    [
        "THIRD-PARTY-NOTICES.TXT", "verovio.dll", "verovio", "README", "LGPL", "GPL", "jsonxx", "pugixml", "midifile", "miniz-cpp",
        "tuning-library", "dirent", "CRC", "SIL OFL", "Direct2D", "SVG", "Alexander Holm", "kHz", "Ogg Vorbis", "WASAPI",
        "PDMX", "MuseScore.com", "Microsoft", "NuGet", "Roland Piano App", "FP-10", "iOS",
    ];

    /// <summary>XAML attributes that show text.</summary>
    private static readonly HashSet<string> LabelAttributes =
    [
        "Text", "Content", "Header", "Title", "PlaceholderText", "ToolTipService.ToolTip", "OnContent", "OffContent", "AutomationProperties.Name",
        "PrimaryButtonText", "SecondaryButtonText", "CloseButtonText", "Message",
    ];

    /// <summary>
    /// Literal labels that stay as they are in either language: the app's name, and the import form's example values
    /// for the English composer and the tag keys (data, typed in that form).
    /// </summary>
    private static readonly HashSet<string> LiteralLabels = ["Piano Coach", "Traditional", "folk, hands-together"];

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
    public void LevelAndIntervalNamesHaveAString()
    {
        var levels = DrillLevels.Names.Concat(KeyLevels.Names).Concat(EarLevels.Names).Concat(IntervalLevels.Names)
            .Select(n => "Level" + string.Concat(n.Where(char.IsLetter)));
        var intervals = EarItem.All.Select(i => "Interval" + string.Concat(i.Label.Where(char.IsLetterOrDigit)));
        var missing = levels.Concat(intervals).Where(k => !Strings.Table.ContainsKey(k)).ToList();
        Assert.Empty(missing);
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
            .Where(e => LatinWord().Matches(NamesInChinese.Aggregate(PlaceholderPattern().Replace(e.Value.Zh, ""), (s, n) => s.Replace(n, "", StringComparison.Ordinal)))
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
                        && !a.Value.StartsWith('{') && !LiteralLabels.Contains(a.Value))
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
    public void CodeLabelsComeFromTheStringTable()
    {
        var literal = Directory.EnumerateFiles(AppDir, "*.cs")
            .Where(file => Path.GetFileName(file) != "Strings.cs")
            .SelectMany(file => LiteralLabelsIn(File.ReadAllText(file)).Select(label => $"{Path.GetFileName(file)}: {label}"))
            .ToList();
        Assert.Empty(literal);
    }

    [Fact]
    public void CodeLabelCheckFindsLiteralsInLabelsOnly()
    {
        const string code = """
            save.Content = "Save"; // a label
            a.Text = Strings.Get("Save"); b.Text = $"{n} note{(n == 1 ? "" : "s")}";
            c.Header = new TextBlock { Text = Strings.Format("Level", n), Style = (Style)Resources["BodyStyle"] };
            d.Title = "♩ = " + n; e.TextWrapping = TextWrapping.Wrap; f.Message = x ? "\uE710" : "Traditional";
            Show(InfoBarSeverity.Error, "Oops", $"Saved {name}", Strings.Get("Keep"));
            Show(InfoBarSeverity.Success, Strings.Format("Saved", name), ex.Message);
            AutomationProperties.SetName(zoom, "Zoom"); AutomationProperties.SetName(b, Strings.Get("Back"));
            """;
        Assert.Equal(["Save", "s", " note", "Oops", "Saved ", "Zoom"], LiteralLabelsIn(code));
    }

    [Fact]
    public void CheckFindsLiteralsAndIgnoresComments()
    {
        const string code = "// 曲库 comment\n/* 设置 */ var a = \"Library\"; var b = $\"最佳 {x} Best\"; var c = '\"';";
        Assert.Equal(["Library", "最佳 {x} Best"], StringLiterals(code));
    }

    /// <summary>
    /// The visible text of string literals with letters assigned to a label property or passed to a notice or
    /// screen-reader name call, unless the literal is a
    /// <see cref="Strings"/> key, a resource key or an allowed <see cref="LiteralLabels"/> entry. An object created in
    /// the assignment is skipped: its own label properties are matched on their own.
    /// </summary>
    private static List<string> LiteralLabelsIn(string code)
    {
        var literals = Literals(code);
        var masked = code.ToCharArray();
        foreach (var l in literals.Where(l => l.Depth == 0))
        {
            Array.Fill(masked, ' ', l.Start, l.End - l.Start);
        }

        var plain = new string(masked);
        var spans = new List<(int Start, int End)>();
        foreach (Match m in LabelAssignment().Matches(plain))
        {
            var start = m.Index + m.Length;
            if (!plain.AsSpan(start).TrimStart().StartsWith("new ", StringComparison.Ordinal))
            {
                spans.Add((start, ExpressionEnd(plain, start, stopAtComma: true)));
            }
        }

        foreach (Match m in LabelCall().Matches(plain))
        {
            var start = m.Index + m.Length;
            spans.Add((start, ExpressionEnd(plain, start, stopAtComma: false)));
        }

        var found = new List<string>();
        foreach (var (start, end) in spans)
        {
            found.AddRange(literals
                .Where(l => l.Start >= start && l.End <= end && LatinWord().IsMatch(Escape().Replace(l.Visible, ""))
                    && !IsKey(plain, l.Start) && !LiteralLabels.Contains(l.Visible))
                .Select(l => l.Visible));
        }

        return found;
    }

    /// <summary>
    /// Whether the literal at <paramref name="at"/> is a key: inside the first argument of Strings.Get or
    /// Strings.Format (through conditionals and grouping parentheses), or an indexer such as a resource lookup.
    /// </summary>
    private static bool IsKey(string code, int at)
    {
        var depth = 0;
        for (var i = at - 1; i >= 0; i--)
        {
            switch (code[i])
            {
                case ')' or ']' or '}':
                    depth++;
                    break;
                case '(' or '[' or '{' when depth > 0:
                    depth--;
                    break;
                case '[':
                    return true;
                case '(':
                    var before = code[..i].TrimEnd();
                    if (before.EndsWith("Strings.Get", StringComparison.Ordinal) || before.EndsWith("Strings.Format", StringComparison.Ordinal))
                    {
                        return true;
                    }

                    if (before.Length > 0 && (char.IsLetterOrDigit(before[^1]) || before[^1] == '_'))
                    {
                        return false;
                    }

                    break;
                case '{' or ',' or ';':
                    return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Where the expression starting at <paramref name="i"/> ends: a top-level ';', a top-level ',' when
    /// <paramref name="stopAtComma"/> (otherwise a whole argument list is covered), or an unmatched bracket.
    /// </summary>
    private static int ExpressionEnd(string code, int i, bool stopAtComma)
    {
        var depth = 0;
        for (; i < code.Length; i++)
        {
            switch (code[i])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}' when depth == 0:
                    return i;
                case ')' or ']' or '}':
                    depth--;
                    break;
                case ';' when depth == 0:
                    return i;
                case ',' when depth == 0 && stopAtComma:
                    return i;
            }
        }

        return i;
    }

    /// <summary>
    /// Every string literal (nested ones in interpolation holes too, at depth 1 or more) with its span, including the
    /// quotes and prefix, and its text outside interpolation holes. Comments and char literals are skipped.
    /// </summary>
    private static List<Literal> Literals(string code)
    {
        var literals = new List<Literal>();
        Scan(code, 0, code.Length, 0, literals);
        return literals;
    }

    private static int Scan(string code, int i, int stop, int depth, List<Literal> literals, bool hole = false)
    {
        var braces = 0;
        while (i < stop)
        {
            var c = code[i];
            if (c == '/' && i + 1 < code.Length && code[i + 1] == '/')
            {
                i = code.IndexOf('\n', i) is var end and >= 0 ? end : code.Length;
            }
            else if (c == '/' && i + 1 < code.Length && code[i + 1] == '*')
            {
                i = code.IndexOf("*/", i + 2, StringComparison.Ordinal) is var end and >= 0 ? end + 2 : code.Length;
            }
            else if (c == '\'')
            {
                i = SkipCharLiteral(code, i);
            }
            else if (c == '"' || (c is '$' or '@' && i + 1 < code.Length && code[i + 1] is '"' or '$' or '@'))
            {
                i = ReadLiteral(code, i, depth, literals);
            }
            else if (hole && c == '{')
            {
                braces++;
                i++;
            }
            else if (hole && c == '}' && braces-- == 0)
            {
                return i;
            }
            else
            {
                i++;
            }
        }

        return i;
    }

    private static int ReadLiteral(string code, int start, int depth, List<Literal> literals)
    {
        var i = start;
        var verbatim = false;
        var interpolated = false;
        for (; code[i] != '"'; i++)
        {
            verbatim |= code[i] == '@';
            interpolated |= code[i] == '$';
        }

        var visible = new StringBuilder();
        for (i++; i < code.Length; i++)
        {
            var c = code[i];
            if (!verbatim && c == '\\')
            {
                visible.Append(code, i, Math.Min(2, code.Length - i));
                i++;
            }
            else if (c == '"' && verbatim && i + 1 < code.Length && code[i + 1] == '"')
            {
                visible.Append('"');
                i++;
            }
            else if (c == '"' || (!verbatim && c == '\n'))
            {
                break;
            }
            else if (interpolated && c is '{' or '}' && i + 1 < code.Length && code[i + 1] == c)
            {
                visible.Append(c);
                i++;
            }
            else if (interpolated && c == '{')
            {
                i = Scan(code, i + 1, code.Length, depth + 1, literals, hole: true);
            }
            else
            {
                visible.Append(c);
            }
        }

        literals.Add(new Literal(start, Math.Min(i + 1, code.Length), depth, visible.ToString()));
        return i + 1;
    }

    private sealed record Literal(int Start, int End, int Depth, string Visible);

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

    [GeneratedRegex(@"\b(?:Text|Content|Header|Title|PlaceholderText|PrimaryButtonText|SecondaryButtonText|CloseButtonText|Message)\s*=(?![=>])")]
    private static partial Regex LabelAssignment();

    /// <summary>Calls whose arguments are all shown text: notices and screen-reader names.</summary>
    [GeneratedRegex(@"\b(?:Show|ShowReadFailed|AutomationProperties\.SetName)\(")]
    private static partial Regex LabelCall();

    [GeneratedRegex(@"\\(?:u[0-9A-Fa-f]{4}|.)")]
    private static partial Regex Escape();

    [GeneratedRegex(@"(?:Strings\.(?:Get|Format)\(""|\{local:L Key=)(?<key>\w+)")]
    private static partial Regex KeyUse();
}
