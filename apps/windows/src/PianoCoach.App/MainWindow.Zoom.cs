using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Practice;
using PianoCoach.Score;
using Windows.System;

namespace PianoCoach.App;

/// <summary>Score zoom: − / % / + buttons, Ctrl −/+/0, Ctrl + wheel and pinch (in <see cref="ScoreView"/>); remembered per profile.</summary>
public sealed partial class MainWindow
{
    private ZoomPreferences? _zoomPreferences;
    private bool _applyingProfileZoom;

    private void InitZoom()
    {
        Score.ZoomChanged += (_, _) => OnScoreZoomChanged();
        Score.RenderFailed += (_, reason) => Show(InfoBarSeverity.Error, Strings.Get("NLayoutFailed"), Strings.Format("NLayoutFailedBody", reason));
        Root.PreviewKeyDown += OnZoomKey;
        UpdateZoomButtons();
    }

    /// <summary>Puts on the zoom <paramref name="p"/> last used (100% the first time).</summary>
    private void ApplyProfileZoom(Profile p)
    {
        _zoomPreferences ??= new ZoomPreferences(Path.Combine(HistoryDir, "zoom.json"));
        _applyingProfileZoom = true;
        try
        {
            Score.SetZoom(_zoomPreferences.For(p.Id));
        }
        finally
        {
            _applyingProfileZoom = false;
        }
        UpdateZoomButtons();
    }

    private void OnScoreZoomChanged()
    {
        UpdateZoomButtons();
        if (_applyingProfileZoom || _profile is not { } p || _zoomPreferences is null)
        {
            return;
        }

        // A few bytes, written in order on the UI thread so the last zoom is the one kept. If the file cannot be read
        // or written now, the zoom still applies and is kept in memory until it can be saved.
        if (!_zoomPreferences.Remember(p.Id, Score.ZoomPercent) && _zoomPreferences.NewSaveFailure)
        {
            // Once per run of failures; the zoom applies now and is saved when the file can be written again.
            Show(InfoBarSeverity.Warning, Strings.Get("NZoomNotSaved"), Strings.Format("NZoomNotSavedBody", Score.ZoomPercent, _zoomPreferences.LastError));
        }
    }

    private void UpdateZoomButtons()
    {
        var zoom = Score.ZoomPercent;
        ZoomResetButton.Content = $"{zoom}%";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ZoomResetButton, Strings.Format("NZoomResetName", zoom));
        ZoomOutButton.IsEnabled = zoom > ScoreZoom.Min;
        ZoomInButton.IsEnabled = zoom < ScoreZoom.Max;
        SyncZoomDefaultBox();
    }

    private void OnZoomOut(object sender, RoutedEventArgs e) => Score.SetZoom(ScoreZoom.Out(Score.ZoomPercent));

    private void OnZoomIn(object sender, RoutedEventArgs e) => Score.SetZoom(ScoreZoom.In(Score.ZoomPercent));

    private void OnZoomReset(object sender, RoutedEventArgs e) => Score.SetZoom(ScoreZoom.Default);

    // Ctrl + / Ctrl − zoom by a step, Ctrl 0 goes back to 100% (the systems always fill the width).
    private void OnZoomKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (!Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
            || Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox or PasswordBox or RichEditBox)
        {
            return;
        }

        int? zoom = e.Key switch
        {
            VirtualKey.Add or (VirtualKey)187 => ScoreZoom.In(Score.ZoomPercent),
            VirtualKey.Subtract or (VirtualKey)189 => ScoreZoom.Out(Score.ZoomPercent),
            VirtualKey.Number0 or VirtualKey.NumberPad0 => ScoreZoom.Default,
            _ => null,
        };
        if (zoom is { } z)
        {
            Score.SetZoom(z);
            e.Handled = true;
        }
    }
}
