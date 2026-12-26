using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PianoCoach.Score;

/// <summary>Progress of a recognition run: <paramref name="Fraction"/> 0..1, the page being read and the Audiveris step.</summary>
public sealed record OmrProgress(double Fraction, int Sheet, int Sheets, string Step);

/// <summary>One MusicXML file Audiveris wrote; <paramref name="Movement"/> is 0 for a single-movement score, else 1, 2…</summary>
public sealed record OmrOutput(string Path, int Movement, long Bytes);

/// <summary>
/// The result line of tools/omr/omr.py --json. <see cref="Ok"/> false is fatal: there is no MusicXML to load. Errors
/// with <see cref="Ok"/> true are pages that failed while others converted; they are shown, not fatal.
/// </summary>
public sealed record OmrResult
{
    public const string PythonMissing = "python-missing";
    public const string Cancelled = "cancelled";
    public const string WrapperFailed = "wrapper-failed";
    public const string LowResolution = "low-resolution";
    public const string StepTimeout = "step-timeout";

    /// <summary>Set by the app, not the wrapper: the recognised score does not cover the page (<see cref="OmrCompleteness"/>).</summary>
    public const string Incomplete = "incomplete";

    public bool Ok { get; init; }

    /// <summary>ok, bad-input, audiveris-missing, failed, low-resolution, step-timeout, no-output, timeout; or python-missing, cancelled, wrapper-failed from <see cref="OmrRunner"/>.</summary>
    public string Code { get; init; } = "";

    /// <summary>For low-resolution: the staff interline in pixels that Audiveris measured (too small to read).</summary>
    public int? Interline { get; init; }

    /// <summary>For step-timeout: the Audiveris step that ran out of time and its limit.</summary>
    [JsonPropertyName("stepTimeout")]
    public OmrStepTimeout? TimedOut { get; init; }

    public string Message { get; init; } = "";

    public IReadOnlyList<OmrOutput> Outputs { get; init; } = [];

    /// <summary>The Audiveris project (.omr) to open in the Audiveris editor to fix recognition errors.</summary>
    public string? Book { get; init; }

    public string? Log { get; init; }

    public string? OutputDir { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IReadOnlyList<string> Errors { get; init; } = [];

    public int? ExitCode { get; init; }

    /// <summary>The Audiveris executable that ran (or was found), for "Fix in Audiveris".</summary>
    public string? Audiveris { get; init; }

    public int Sheets { get; init; }

    public static OmrResult Failure(string code, string message) => new() { Code = code, Message = message };
}

/// <summary>Audiveris stopped a page because <paramref name="Step"/> ran past <paramref name="Seconds"/>.</summary>
public sealed record OmrStepTimeout(int Seconds, string Step);

/// <summary>The JSON Lines contract of tools/omr/omr.py --json: progress events, then exactly one result.</summary>
public static class OmrJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>An <see cref="OmrProgress"/> or <see cref="OmrResult"/>, or null for a line that is not an event (blank, text, other JSON).</summary>
    public static object? Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || line.TrimStart()[0] != '{')
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("event", out var kind))
            {
                return null;
            }

            return kind.GetString() switch
            {
                "progress" => new OmrProgress(
                    Math.Clamp(Number(root, "fraction"), 0, 1),
                    (int)Number(root, "sheet"),
                    (int)Number(root, "sheets"),
                    root.TryGetProperty("step", out var step) && step.ValueKind == JsonValueKind.String ? step.GetString()! : ""),
                "result" => root.Deserialize<OmrResult>(Options),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static double Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}

/// <summary>A way to start Python 3: the "py -3" launcher, else python on PATH.</summary>
public sealed record PythonCommand(string File, IReadOnlyList<string> Arguments)
{
    public static IReadOnlyList<PythonCommand> Candidates { get; } =
    [
        new("py", ["-3"]),
        new("python", []),
        new("python3", []),
    ];

    public override string ToString() => string.Join(' ', [File, .. Arguments]);
}

/// <summary>
/// Runs tools/omr/omr.py (shipped with the app) on an image or PDF. Audiveris is a separate program the user installs
/// (AGPL; never bundled): the wrapper finds it and reports audiveris-missing with an install hint otherwise.
/// Cancelling kills the whole process tree, Audiveris included.
/// </summary>
public static class OmrRunner
{
    public const string PythonHint =
        "Recognising images needs Python 3.10 or later. Install it from https://www.python.org/downloads/ (tick \"Add python.exe to PATH\") or run: winget install Python.Python.3.12";

    /// <summary>Exit codes 9009 (cmd "not recognized") and 49 (the Microsoft Store python alias) mean there is no real Python.</summary>
    private static readonly int[] NoPythonExitCodes = [9009, 49];

    public static async Task<OmrResult> RunAsync(
        string script,
        string source,
        string outputDir,
        IProgress<OmrProgress>? progress = null,
        IReadOnlyList<PythonCommand>? pythons = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        int? stepTimeout = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(outputDir);
        if (!File.Exists(script))
        {
            return OmrResult.Failure(OmrResult.WrapperFailed, $"The recognition script is missing: {script}. Reinstall Piano Coach.");
        }

        foreach (var python in pythons ?? PythonCommand.Candidates)
        {
            var attempt = await TryRunAsync(python, script, source, outputDir, stepTimeout, progress, environment, cancel).ConfigureAwait(false);
            if (attempt is not null)
            {
                return attempt;
            }
        }

        return OmrResult.Failure(OmrResult.PythonMissing, PythonHint);
    }

    /// <summary>Null when this Python could not be started (try the next one).</summary>
    private static async Task<OmrResult?> TryRunAsync(
        PythonCommand python,
        string script,
        string source,
        string outputDir,
        int? stepTimeout,
        IProgress<OmrProgress>? progress,
        IReadOnlyDictionary<string, string?>? environment,
        CancellationToken cancel)
    {
        var start = new ProcessStartInfo(python.File)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in python.Arguments)
        {
            start.ArgumentList.Add(a);
        }

        foreach (var a in new[] { "-X", "utf8", script, "--json", "--output", outputDir })
        {
            start.ArgumentList.Add(a);
        }

        if (stepTimeout is { } limit)
        {
            start.ArgumentList.Add("--step-timeout");
            start.ArgumentList.Add(limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        start.ArgumentList.Add("--");
        start.ArgumentList.Add(source);

        start.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var (name, value) in environment ?? new Dictionary<string, string?>())
        {
            start.Environment[name] = value;
        }

        using var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start())
            {
                return null;
            }
        }
        catch (Win32Exception)
        {
            return null;
        }

        process.StandardInput.Close();
        OmrResult? result = null;
        var sawOutput = false;
        var stderr = new StringBuilder();
        var errorPump = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                if (stderr.Length < 8000)
                {
                    stderr.AppendLine(line);
                }
            }
        }, CancellationToken.None);
        using (cancel.Register(() => Kill(process)))
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync(CancellationToken.None).ConfigureAwait(false)) is not null)
            {
                sawOutput |= line.Length > 0;
                switch (OmrJson.Parse(line))
                {
                    case OmrProgress p:
                        progress?.Report(p);
                        break;
                    case OmrResult r:
                        result = r;
                        break;
                }
            }

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await errorPump.ConfigureAwait(false);
        }

        if (cancel.IsCancellationRequested)
        {
            return OmrResult.Failure(OmrResult.Cancelled, "Recognition was cancelled.");
        }

        if (result is not null)
        {
            return result;
        }

        if (!sawOutput && NoPythonExitCodes.Contains(process.ExitCode))
        {
            return null;
        }

        var detail = stderr.ToString().Trim();
        var last = detail.Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim();
        return OmrResult.Failure(
            OmrResult.WrapperFailed,
            $"The recognition script stopped (exit code {process.ExitCode}) with \"{python}\"{(last is null ? "." : $": {last}")}");
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already exited.
        }
    }
}

/// <summary>
/// Library metadata of an imported score, kept next to it as &lt;name&gt;.meta.json. The fields follow the "piece" record
/// of fixtures/library/catalog.schema.json (bilingual title, level 1..6 or null for unrated, tag slugs, source "imported")
/// so the file can be merged into the catalog; <see cref="Origin"/>, <see cref="Book"/> and <see cref="Export"/> say where
/// a recognised score came from, so it can be fixed in Audiveris and re-imported.
/// </summary>
public sealed record ScoreMeta
{
    public const string Suffix = ".meta.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public int SchemaVersion { get; init; } = 1;

    public BilingualTitle Title { get; init; } = new("", "");

    /// <summary>The composer as given on import; null in a sidecar written before composers were asked for (the file's is used).</summary>
    public BilingualTitle? Composer { get; init; }

    /// <summary>1..6, or null for 未分级 Unrated.</summary>
    public int? Level { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public string Source { get; init; } = "imported";

    /// <summary>"omr" for a score recognised from an image or PDF, "musicxml" for a MusicXML import.</summary>
    public string Origin { get; init; } = "musicxml";

    /// <summary>The original image or PDF.</summary>
    public string? Original { get; init; }

    /// <summary>The Audiveris project (.omr) to fix the recognition in.</summary>
    public string? Book { get; init; }

    /// <summary>The .mxl Audiveris exported; when it changes (re-exported after a fix) the score is re-imported from it.</summary>
    public string? Export { get; init; }

    public static string PathFor(string scorePath)
    {
        ArgumentNullException.ThrowIfNull(scorePath);
        return Path.ChangeExtension(scorePath, null) + Suffix;
    }

    /// <summary>
    /// Catalog tag slugs (a-z, 0-9, single hyphens) from comma-separated text: "Folk, Hands together" gives folk and
    /// hands-together. Characters outside a-z and 0-9 separate words; a tag with none (儿歌) is dropped.
    /// </summary>
    public static IReadOnlyList<string> ParseTags(string? text)
    {
        var tags = new List<string>();
        foreach (var raw in (text ?? "").Split([',', ';', '，', '、', '；'], StringSplitOptions.RemoveEmptyEntries))
        {
            var words = new string([.. raw.ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : ' ')])
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var slug = string.Join('-', words);
            if (slug.Length > 0 && !tags.Contains(slug))
            {
                tags.Add(slug);
            }
        }

        return tags;
    }

    public static ScoreMeta? Load(string scorePath)
    {
        var path = PathFor(scorePath);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<ScoreMeta>(File.ReadAllText(path), Options) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(string scorePath)
    {
        if (Level is < 1 or > 6)
        {
            throw new ArgumentOutOfRangeException(nameof(scorePath), Level, "The level is 1..6 or unrated.");
        }

        var path = PathFor(scorePath);
        var partial = path + ".partial";
        File.WriteAllText(partial, JsonSerializer.Serialize(this, Options), new UTF8Encoding(false));
        File.Move(partial, path, true);
    }

    /// <summary>Writes the sidecar of a score being imported, never over an existing file; on failure nothing of it is left. Returns its path.</summary>
    internal string Commit(string scorePath)
    {
        if (Level is < 1 or > 6)
        {
            throw new ArgumentOutOfRangeException(nameof(scorePath), Level, "The level is 1..6 or unrated.");
        }

        var path = PathFor(scorePath);
        var partial = $"{path}.{Guid.NewGuid():N}.partial";
        try
        {
            File.WriteAllText(partial, JsonSerializer.Serialize(this, Options), new UTF8Encoding(false));
            File.Move(partial, path, false);
            return path;
        }
        catch
        {
            try
            {
                File.Delete(partial);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The original error is the one to report; the next start sweeps it.
            }

            throw;
        }
    }
}

public sealed record BilingualTitle(string Zh, string En)
{
    /// <summary>"小星星 · Twinkle", or whichever one is set.</summary>
    public string Display(string fallback) =>
        (Zh.Trim(), En.Trim()) switch
        {
            ({ Length: > 0 } zh, { Length: > 0 } en) when zh != en => $"{zh} · {en}",
            ({ Length: > 0 } zh, _) => zh,
            (_, { Length: > 0 } en) => en,
            _ => fallback,
        };
}

/// <summary>
/// The free programs used for big repairs, both installed separately: MuseScore (edit the notation) and Audiveris (fix
/// the recognition). Looked up the way their Windows installers place them; MUSESCORE / AUDIVERIS override.
/// </summary>
public static class ExternalEditors
{
    public const string MuseScoreHint =
        "MuseScore 4 was not found. Install it free from https://musescore.org/download (or: winget install Musescore.Musescore), or set MUSESCORE to the full path of MuseScore4.exe.";

    public const string AudiverisHint =
        "Audiveris was not found. Install Audiveris 5.11 or later from https://github.com/Audiveris/audiveris/releases (Audiveris-<version>-windowsConsole-x86_64.msi), or set AUDIVERIS to the full path of Audiveris.exe.";

    public static string? FindMuseScore(Func<string, string?>? env = null, Func<string, bool>? exists = null) =>
        Find("MUSESCORE", [@"MuseScore 4\bin\MuseScore4.exe", @"MuseScore 3\bin\MuseScore3.exe"], env, exists);

    /// <summary><paramref name="known"/> (where it ran from at import) first, if it is still there.</summary>
    public static string? FindAudiveris(string? known = null, Func<string, string?>? env = null, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        return known is not null && exists(known) ? known : Find("AUDIVERIS", [@"Audiveris\Audiveris.exe", @"Audiveris\bin\Audiveris.bat"], env, exists);
    }

    private static string? Find(string variable, string[] relative, Func<string, string?>? env, Func<string, bool>? exists)
    {
        env ??= Environment.GetEnvironmentVariable;
        exists ??= File.Exists;
        if (env(variable) is { Length: > 0 } set)
        {
            var file = set.Trim('"');
            if (exists(file))
            {
                return file;
            }

            return relative.Select(r => Path.Combine(file, Path.GetFileName(r))).FirstOrDefault(exists);
        }

        var bases = new[] { env("ProgramW6432"), env("ProgramFiles"), env("ProgramFiles(x86)"), env("LOCALAPPDATA") is { } local ? Path.Combine(local, "Programs") : null };
        return bases.OfType<string>().Where(b => b.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(b => relative.Select(r => Path.Combine(b, r)))
            .FirstOrDefault(exists);
    }
}
