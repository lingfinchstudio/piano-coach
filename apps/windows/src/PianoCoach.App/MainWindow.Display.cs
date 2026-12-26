using System.Text.Json;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Input;
using PianoCoach.Score;

namespace PianoCoach.App;

/// <summary>Settings › Display (docs/ux.md): the app's theme (saved for the app) and this profile's score zoom.</summary>
public sealed partial class MainWindow
{
    private static readonly ElementTheme[] Themes = [ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark];
    private static readonly string[] ThemeNames = ["system", "light", "dark"];
    private bool _syncingDisplay;

    private static string DisplayFile => Path.Combine(HistoryDir, "display.json");

    private void InitDisplay()
    {
        _syncingDisplay = true;
        ThemeBox.ItemsSource = new[] { Strings.Get("ThemeSystem"), Strings.Get("ThemeLight"), Strings.Get("ThemeDark") };
        ZoomDefaultBox.ItemsSource = ScoreZoom.Steps.Select(s => $"{s}%").ToList();
        var (saved, problem) = LoadTheme(DisplayFile);
        if (problem is not null)
        {
            Show(InfoBarSeverity.Warning, Strings.Get("NDisplayReadFailed"),
                Strings.Format("NDisplayReadFailedBody", problem));
        }

        var theme = TestTheme() ?? saved;
        ThemeBox.SelectedIndex = Array.IndexOf(Themes, theme);
        _syncingDisplay = false;
        ApplyTheme(theme);
        ScoreTheme.Follow(Root);
        ThemeBox.SelectionChanged += (_, _) => OnThemeChanged();
        ZoomDefaultBox.SelectionChanged += (_, _) => OnZoomDefaultChanged();
        InitFingering();
    }

    // The end-to-end test shoots the dark theme.
    private static ElementTheme? TestTheme() =>
        MidiInputService.FakePianoEnabled && Environment.GetEnvironmentVariable("PIANOCOACH_THEME") == "Dark" ? ElementTheme.Dark : null;

    /// <summary>The saved theme; the system theme when none was saved yet, or with the problem when the file is unusable.</summary>
    internal static (ElementTheme Theme, string? Problem) LoadTheme(string file)
    {
        try
        {
            // Only a missing file is a first run; anything else in its place (a folder, a locked file) is reported.
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("theme", out var t) || t.ValueKind != JsonValueKind.String)
            {
                return (ElementTheme.Default, Strings.Get("NThemeMissing"));
            }

            var i = Array.IndexOf(ThemeNames, t.GetString());
            return i >= 0 ? (Themes[i], null) : (ElementTheme.Default, Strings.Format("NThemeUnknown", t.GetString()));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return (ElementTheme.Default, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return (ElementTheme.Default, ex.Message);
        }
    }

    private void ApplyTheme(ElementTheme theme)
    {
        Root.RequestedTheme = theme;
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    private void OnThemeChanged()
    {
        if (_syncingDisplay || ThemeBox.SelectedIndex < 0)
        {
            return;
        }

        var i = ThemeBox.SelectedIndex;
        ApplyTheme(Themes[i]);
        SaveDisplay();
    }

    /// <summary>Saves the theme and which fingering is shown to display.json.</summary>
    private void SaveDisplay()
    {
        var temp = DisplayFile + ".tmp";
        try
        {
            Directory.CreateDirectory(HistoryDir);
            var theme = ThemeNames[Math.Max(0, ThemeBox.SelectedIndex)];
            File.WriteAllText(temp, JsonSerializer.Serialize(new Dictionary<string, object> { ["theme"] = theme, ["fingering"] = FingeringNames[(int)_fingering] }));
            File.Move(temp, DisplayFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(InfoBarSeverity.Warning, Strings.Get("NDisplayNotSaved"), Strings.Format("NAppliedNotRemembered", ex.Message));
        }
    }

    private void OnZoomDefaultChanged()
    {
        if (!_syncingDisplay && ZoomDefaultBox.SelectedIndex >= 0)
        {
            Score.SetZoom(ScoreZoom.Steps[ZoomDefaultBox.SelectedIndex]);
        }
    }

    /// <summary>Shows the score's zoom in Display (empty for a zoom between the steps, from Ctrl + wheel or pinch).</summary>
    private void SyncZoomDefaultBox()
    {
        if (ZoomDefaultBox.ItemsSource is null)
        {
            return;
        }

        _syncingDisplay = true;
        ZoomDefaultBox.SelectedIndex = ScoreZoom.Steps.ToList().IndexOf(Score.ZoomPercent);
        ZoomDefaultBox.PlaceholderText = $"{Score.ZoomPercent}%";
        _syncingDisplay = false;
    }
}
