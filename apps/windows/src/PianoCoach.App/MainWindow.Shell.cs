using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PianoCoach.Practice;

namespace PianoCoach.App;

/// <summary>
/// The app shell (docs/ux.md redesign): a NavigationView with 首页, 曲库, 记录 and 设置, and the practice screen, which
/// takes the window without the pane. Pages are panels of one window, so a practice keeps running while another page is
/// shown; the top bar offers to return to it.
/// </summary>
public sealed partial class MainWindow
{
    private enum Screen { Home, Library, Records, Settings, Detail, Practice, Drill, Scales }

    private Screen _screen = Screen.Home;
    private bool _practiceOpened;
    private bool _syncingNav;

    private void InitShell()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        Nav.Loaded += (_, _) =>
        {
            if (Nav.SettingsItem is NavigationViewItem settings)
            {
                settings.Content = Strings.Get("Settings");
                AutomationProperties.SetName(settings, Strings.Get("Settings"));
                AutomationProperties.SetAutomationId(settings, "NavSettings");
            }
        };
        _syncingNav = true;
        Nav.SelectedItem = NavHome;
        _syncingNav = false;
        Score.HiddenWidth = PracticeScoreWidth;
        ScoreBox.SelectionChanged += (_, _) =>
        {
            if (_screen == Screen.Practice)
            {
                PageTitle.Text = PracticeTitle();
            }

            if (_screen == Screen.Detail)
            {
                RefreshDetail();
            }

            RefreshHome();
        };
        // On the detail page its own navigation item is selected; clicking it again goes back to that page.
        Nav.ItemInvoked += (_, a) =>
        {
            if (_screen == Screen.Detail && ReferenceEquals(a.InvokedItemContainer, Nav.SelectedItem))
            {
                ShowScreen(a.IsSettingsInvoked ? Screen.Settings : ReferenceEquals(Nav.SelectedItem, NavHome) ? Screen.Home : Screen.Library);
            }
        };
        TopBar.SizeChanged += (_, _) => FitTopBar();
        PageTitle.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => FitTopBar());
        ProfileNameText.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => FitTopBar());
        PracticeModeText.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => FitTopBar());
        UpdateDevicePill();
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_syncingNav)
        {
            return;
        }

        ShowScreen(args.IsSettingsSelected ? Screen.Settings : (args.SelectedItem as NavigationViewItem)?.Tag switch
        {
            "library" => Screen.Library,
            "records" => Screen.Records,
            _ => Screen.Home,
        });
    }

    // The score view's width on the practice screen while it is not laid out (another page shown, or just switched to):
    // from the pages' laid-out width, which practice widens by the pane's (it starts the pages at the navigation view's
    // left edge). 0 when the pages are not laid out yet.
    private double PracticeScoreWidth()
    {
        if (Pages.ActualWidth <= 1 || Pages.XamlRoot is null || Score.InsetWithin(Pages) is not { } inset)
        {
            return 0;
        }

        var pane = Math.Max(0, Pages.TransformToVisual(Nav).TransformPoint(default).X);
        return Pages.ActualWidth + pane - inset;
    }

    private void ShowScreen(Screen screen)
    {
        // Back from practice goes to the piece's detail page; Back from there to the page it was opened from.
        if (screen is Screen.Practice or Screen.Detail && _screen is not (Screen.Practice or Screen.Detail))
        {
            _detailReturn = _screen;
        }

        if (screen != Screen.Drill)
        {
            LeaveDrill();
        }

        if (screen != Screen.Practice)
        {
            LeavePerformance(); // going back (or anywhere else) leaves a performance; one under way is discarded
        }

        _screen = screen;
        DrillPage.Visibility = Shown(screen == Screen.Drill);
        HomePage.Visibility = Shown(screen == Screen.Home);
        ScalesPage.Visibility = Shown(screen == Screen.Scales);
        LibraryPage.Visibility = Shown(screen == Screen.Library);
        RecordsPage.Visibility = Shown(screen == Screen.Records);
        SettingsPage.Visibility = Shown(screen == Screen.Settings);
        PracticePage.Visibility = Shown(screen == Screen.Practice);
        DetailPage.Visibility = Shown(screen == Screen.Detail);
        Nav.IsPaneVisible = screen is not (Screen.Practice or Screen.Drill);
        PracticeBack.Visibility = Shown(screen is Screen.Practice or Screen.Detail or Screen.Drill or Screen.Scales);
        // docs/ux.md Practice screen: the top bar has only back, the title and the piano pill; the menu is on the toolbar.
        PracticeDot.Visibility = Shown(screen == Screen.Drill);
        DrillLevelText.Visibility = Shown(screen == Screen.Drill);
        DevicePill.Visibility = Shown(screen != Screen.Drill);
        ProfileButton.Visibility = Shown(screen is not (Screen.Practice or Screen.Drill));
        RefreshPracticeMode();
        Grid.SetRow(Notice, screen == Screen.Practice ? 2 : 1);
        UpdateIme();
        if (screen != Screen.Practice)
        {
            _pendingListen = null;
            _pendingTake = null;
            HidePracticePopovers();
        }

        ResumePracticeButton.Visibility = Shown(screen is not (Screen.Practice or Screen.Drill) && _practiceOpened);
        PageTitle.Text = screen switch
        {
            Screen.Library => Strings.Get("Library"),
            Screen.Records => Strings.Get("History"),
            Screen.Settings => Strings.Get("Settings"),
            Screen.Practice or Screen.Detail => PracticeTitle(),
            Screen.Drill => DrillTitle,
            Screen.Scales => Strings.Get("Scales"),
            _ => Strings.Get("Home"),
        };
        if (screen != Screen.Practice)
        {
            // The detail page belongs to the page it was opened from (Home, with Scales, or Library).
            _syncingNav = true;
            Nav.SelectedItem = (screen == Screen.Detail ? (_detailReturn is Screen.Home or Screen.Scales ? Screen.Home : Screen.Library) : screen) switch
            {
                Screen.Library => NavLibrary,
                Screen.Records => NavRecords,
                Screen.Settings => Nav.SettingsItem,
                _ => NavHome,
            };
            _syncingNav = false;
        }

        switch (screen)
        {
            case Screen.Home:
                RefreshHome();
                break;
            case Screen.Library:
                ShowLibrary();
                break;
            case Screen.Scales:
                RefreshScales();
                break;
            case Screen.Detail:
                EnterDetail();
                break;
            case Screen.Settings:
                SettingsImport.IsEnabled = SettingsOmrImport.IsEnabled = ImportItem.IsEnabled;
                break;
        }

        RefreshPerformance();
        FitTopBar();
    }

    private static Visibility Shown(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private string PracticeTitle() => _perf?.Sight is not null ? Strings.Get("SightReading") : ScoreBox.SelectedItem is ScoreEntry e ? e.Both : Strings.Get("Practice");

    /// <summary>Opens the practice screen on <paramref name="entry"/> (the current piece if null).</summary>
    private void OpenPractice(ScoreEntry? entry = null)
    {
        if (entry is not null && !ReferenceEquals(ScoreBox.SelectedItem, entry))
        {
            ScoreBox.SelectedItem = entry;
        }

        _practiceOpened = true;
        ShowScreen(Screen.Practice);
    }

    private void OnHomeContinue(object sender, RoutedEventArgs e) => OpenPractice(ContinuePiece());

    /// <summary>
    /// 首页's piece: the open practice's score, else this profile's most recently practised piece, else the selected score.
    /// Only library pieces: an open scale gives way to the recent piece, else the first one (docs/ux.md Scales).
    /// </summary>
    private ScoreEntry? ContinuePiece()
    {
        var selected = ScoreBox.SelectedItem is ScoreEntry s && !IsScale(s) ? s : null;
        return (_practiceOpened ? selected : null) ?? RecentPieces().FirstOrDefault() ?? selected ?? Scores.FirstOrDefault();
    }

    private void OnResumePractice(object sender, RoutedEventArgs e) => OpenPractice();

    private void OnPracticeBack(object sender, RoutedEventArgs e) => GoBack();

    /// <summary>Practice and its report go back to the piece's detail page (docs/ux.md flow); the detail page to where it was opened from.</summary>
    private void GoBack() => ShowScreen(_screen switch { Screen.Practice => _perf?.Sight is not null ? Screen.Home : Screen.Detail, Screen.Drill or Screen.Scales => Screen.Home, _ => _detailReturn });

    /// <summary>
    /// The piano status in the top bar: a green dot, the device and its input status (whether notes have arrived since it
    /// connected: connected alone is no proof that key presses reach the app), or "not connected".
    /// </summary>
    private void UpdateDevicePill()
    {
        var connected = _connectedDevice is not null;
        DevicePillText.Text = _connectedDevice is { } d ? d.ToString() : Strings.Get("NoPianoConnected");
        DeviceDot.Style = ThemeTokens.Style(connected ? "PcOkDot" : "PcTimingDot");
        UpdateDeviceInput();
        SyncKeyboardToPiano();
    }

    /// <summary>The pill's input status and accessible name; also called on the first note after a connect.</summary>
    private void UpdateDeviceInput()
    {
        var input = PracticeStatus.InputText(_connectedDevice is not null, _receivedNotes, Strings.Chinese);
        DeviceInputText.Text = input ?? "";
        DeviceInputText.Visibility = Shown(input is not null);
        var name = PracticeStatus.PillName(_connectedDevice?.ToString(), _receivedNotes, Strings.Chinese);
        AutomationProperties.SetName(DevicePill, name);
        ToolTipService.SetToolTip(DevicePill, name + "\n" + Strings.Get("PianoConnection"));
        FitTopBar();
    }

    /// <summary>
    /// Fits the top bar's controls next to a readable page title (docs/ux.md Practice screen), so no text is cut off: a
    /// narrow window drops, one step at a time, the pill's device name, the profile button's name, "Back to practice"'s
    /// label and last the pill's status text. The pill's tooltip, accessible name and popover keep the full status.
    /// </summary>
    private void FitTopBar()
    {
        if (TopBar.ActualWidth <= 0)
        {
            return;
        }

        var available = TopBar.ActualWidth - TopBar.Padding.Left - TopBar.Padding.Right - (3 * TopBar.ColumnSpacing)
            - DesiredWidth(PracticeBack) - DesiredWidth(DrillLevelText) - Math.Min(DesiredWidth(PageTitle), TopBarTitleMin);
        var widths = new double[(int)TopBarFit.DotOnly + 1];
        for (var fit = TopBarFit.Full; fit <= TopBarFit.DotOnly; fit++)
        {
            ShowTopBar(fit);
            widths[(int)fit] = DesiredWidth(TopBarActions);
        }

        ShowTopBar(PracticeStatus.FirstFit(available, widths));
    }

    /// <summary>The page title keeps at least this much room in the top bar (it trims beyond it).</summary>
    private const double TopBarTitleMin = 120;

    private void ShowTopBar(TopBarFit fit)
    {
        var hasInput = DeviceInputText.Text.Length > 0;
        DevicePillText.Visibility = Shown(fit == TopBarFit.Full || (!hasInput && fit < TopBarFit.DotOnly));
        ProfileNameText.Visibility = Shown(fit < TopBarFit.NoProfileName);
        ResumePracticeText.Visibility = Shown(fit < TopBarFit.NoResumeLabel);
        DeviceInputText.Visibility = Shown(hasInput && fit < TopBarFit.DotOnly);
    }
    private static double DesiredWidth(FrameworkElement element)
    {
        if (element.Visibility != Visibility.Visible)
        {
            return 0;
        }

        element.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    /// <summary>The practice screen's mode label: the run under way, else the mode selected for the next one.</summary>
    private void RefreshPracticeMode()
    {
        var mode = PracticeStatus.ModeOf(_perf is not null, _tempo is not null, _rhythmRun, _session is not null, TempoMode, RhythmOn);
        var label = PracticeStatus.ModeLabel(mode, Strings.Chinese);
        PracticeModeText.Text = label;
        PracticeModeLabel.Visibility = Shown(_screen == Screen.Practice && label.Length > 0);
        AutomationProperties.SetName(PracticeModeText, label.Length > 0 ? Strings.Format("PracticeModeName", label) : "");
    }

    // ---- Home ----

    private static string HandsName(int index) => index switch { 1 => Strings.Get("RightHand"), 2 => Strings.Get("LeftHand"), _ => Strings.Get("BothHands") };

    private static string Days(int days) => days == 1 ? Strings.Get("DayOne") : Strings.Format("DaysMany", days);

    /// <summary>The pieces of <see cref="Scores"/> this profile practised, most recent first.</summary>
    private List<ScoreEntry> RecentPieces()
    {
        var byId = Scores.GroupBy(ScoreIdOf).ToDictionary(g => g.Key, g => g.First());
        return _entries.OrderByDescending(e => e.FinishedAt).Select(e => e.ScoreId).Distinct()
            .Select(id => byId.GetValueOrDefault(id)).OfType<ScoreEntry>().ToList();
    }

    private void RefreshHome()
    {
        RefreshScalesHome();
        var entry = ContinuePiece();
        HomeContinue.IsEnabled = entry is not null;
        HomePieceTitle.Text = entry?.Both ?? Strings.Get("LibraryEmpty");
        HomePieceDetails.Text = entry is null ? "" : string.Join(" · ", new[]
        {
            entry.Piece.Composer.Zh.Length > 0 ? entry.Piece.Composer.Zh : entry.Piece.Composer.En,
            entry.Imported && entry.Piece.Level is null ? "" : LevelName(entry.Piece.Level),
            Reports.KeyName(entry.Piece.Key), entry.Piece.Metre,
        }.Where(p => p.Length > 0));
        if (entry is not null)
        {
            var best = Stars.Best(_entries, ScoreIdOf(entry));
            HomePieceSetup.Text = SetupText() + (best > 0 ? " · " + Strings.Format("BestStars", Stars.Text(best)) : "");
        }
        else
        {
            HomePieceSetup.Text = "";
        }

        var recent = RecentPieces();
        FillPieces(HomeRecent, HomeRecentHeading, recent.Where(e => e != entry).Take(3));
        var practised = recent.ToHashSet();
        var unpractised = Scores.Where(e => e != entry && !practised.Contains(e) && !e.Imported).ToList();
        FillPieces(HomeSuggest, HomeSuggestHeading,
            unpractised.Where(e => entry is not null && e.Piece.Level == entry.Piece.Level).Concat(unpractised).Distinct().Take(3));
    }

    private void FillPieces(StackPanel host, FrameworkElement heading, IEnumerable<ScoreEntry> pieces)
    {
        host.Children.Clear();
        foreach (var piece in pieces)
        {
            host.Children.Add(PieceButton(piece));
        }

        heading.Visibility = host.Visibility = Shown(host.Children.Count > 0);
    }

    /// <summary>A row that opens a piece's detail page: title, composer and level, and its best stars.</summary>
    private Button PieceButton(ScoreEntry entry)
    {
        var best = Stars.Best(_entries, ScoreIdOf(entry));
        var details = string.Join(" · ", new[] { entry.Piece.Composer.Zh.Length > 0 ? entry.Piece.Composer.Zh : entry.Piece.Composer.En, LevelName(entry.Piece.Level) }
            .Where(p => p.Length > 0));
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = entry.Both, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = details, FontSize = 12, Style = ThemeTokens.Style("PcSecondaryText"), TextTrimming = TextTrimming.CharacterEllipsis },
            },
        });
        var stars = new TextBlock { Text = best > 0 ? Stars.Text(best) : "", VerticalAlignment = VerticalAlignment.Center, Style = ThemeTokens.Style("PcSecondaryText") };
        Grid.SetColumn(stars, 1);
        grid.Children.Add(stars);
        var chevron = new FontIcon { Glyph = "\uE76C", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Style = ThemeTokens.Style("PcSecondaryIcon") };
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);
        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(16, 10, 16, 10),
            CornerRadius = new CornerRadius(8),
        };
        AutomationProperties.SetAutomationId(button, "HomePiece");
        AutomationProperties.SetName(button, entry.Both);
        button.Click += (_, _) => OpenDetail(entry);
        return button;
    }

    // ---- History ----

    private static string Sessions(int sessions) => sessions == 1 ? Strings.Get("SessionOne") : Strings.Format("SessionsMany", sessions);

    private void RefreshRecords(ProgressSummary s)
    {
        var total = s.Total;
        RecordsSummary.Text = s.Sessions == 0 ? Strings.Get("RecordsEmpty")
            : Strings.Format("RecordsSummary", Sessions(s.Sessions), (int)total.TotalHours, total.Minutes, Days(s.DaysThisWeek), s.Streak, s.Stars);
        RecordsSongs.Text = string.Join("\n", s.Scores.Select(x => Strings.Format("RecordsSong", x.Title, Stars.Text(x.BestStars), Sessions(x.Sessions), x.LastPlayed.ToLocalTime())));
        RecordsSongs.Visibility = Shown(s.Scores.Count > 0);
        RefreshDrillSets();
        RefreshEarSets();
        RefreshIntervalSets();
        RefreshSight();
        RefreshRecordsHotspots();
    }
}
