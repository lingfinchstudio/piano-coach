using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using PianoCoach.Practice;

namespace PianoCoach.App;

/// <summary>
/// The song library (D12, docs/ux.md "Library" and "Library (layout)"): the level picker, tag and length filters in the
/// Filters popover with the active ones as removable chips, search in Chinese, English or pinyin, and sorting.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The length chips (docs/ux.md "Library (layout)"): 短/中/长 on the chip, the range in its tooltip and name.</summary>
    private static readonly (PieceLength Length, string Label, string Range)[] LengthChips =
    [
        (PieceLength.Short, Strings.Get("LengthChipShort"), Strings.Get("LengthShort")),
        (PieceLength.Medium, Strings.Get("LengthChipMedium"), Strings.Get("LengthMedium")),
        (PieceLength.Long, Strings.Get("LengthChipLong"), Strings.Get("LengthLong")),
    ];

    /// <summary>A level in the app language (docs/ux.md Language): "1 Starter", or "Unrated" for none.</summary>
    private string LevelName(int? level) =>
        _catalog?.Level(level) is { } l ? $"{l.Level} {Strings.Pick(l.Name.Zh, l.Name.En)}" : Strings.Get("Unrated");

    private static string LengthName(PieceLength length) => length switch
    {
        PieceLength.Short => Strings.Get("LengthWordShort"),
        PieceLength.Medium => Strings.Get("LengthWordMedium"),
        _ => Strings.Get("LengthWordLong"),
    };

    /// <summary>When each score was last practised by this profile.</summary>
    private Func<Piece, DateTimeOffset?> LastPractised()
    {
        var last = _entries.GroupBy(e => e.ScoreId).ToDictionary(g => g.Key, g => g.Max(e => e.FinishedAt));
        var ids = Scores.ToDictionary(s => s.Piece, ScoreIdOf);
        return p => ids.TryGetValue(p, out var id) && last.TryGetValue(id, out var at) ? at : null;
    }

    private Action? _refreshLibrary;

    /// <summary>Shows the Library: built once, then refreshed for the current scores and this profile's history.</summary>
    private void ShowLibrary()
    {
        if (_refreshLibrary is null)
        {
            BuildLibrary();
        }

        _refreshLibrary?.Invoke();
    }

    private void BuildLibrary()
    {
        var catalog = _catalog;
        if (catalog is null || !Scores.Any())
        {
            return;
        }

        var state = new LibraryBrowseState(catalog);
        // True while Refresh sets the level and filter toggles to the state, so their events do not refresh again.
        var syncing = false;
        // The controls' events refresh through this, set once every control below exists.
        Action refresh = () => { };

        const double SearchMinWidth = 220;
        var search = new TextBox { PlaceholderText = Strings.Get("SearchPlaceholder"), MinWidth = SearchMinWidth };
        AutomationProperties.SetAutomationId(search, "LibrarySearch");
        AutomationProperties.SetName(search, Strings.Get("Search"));
        var sort = new ComboBox
        {
            MinWidth = 150,
            ItemsSource = new[] { Strings.Get("SortLevel"), Strings.Get("SortTitle"), Strings.Get("SortRecent") },
            SelectedIndex = 0,
        };
        AutomationProperties.SetAutomationId(sort, "LibrarySort");
        AutomationProperties.SetName(sort, Strings.Get("Sort"));

        // The level picker: All, 1–6 and, only while an imported piece has no level, Unrated; one is always on. The
        // selected one takes the standard accent fill. The named levels wrap in a narrow window, never clipped.
        var levels = new List<(int? Level, ToggleButton Button)>();
        var levelBar = new WrapPanel { HorizontalSpacing = 2, VerticalSpacing = 2 };
        void AddLevel(int? level, string text, string id)
        {
            var button = new ToggleButton { Content = text, Padding = new Thickness(12, 4, 12, 5), BorderThickness = new Thickness(0) };
            AutomationProperties.SetAutomationId(button, id);
            button.Checked += (_, _) =>
            {
                if (!syncing)
                {
                    state.Level = level;
                    refresh();
                }
            };
            button.Unchecked += (_, _) =>
            {
                if (!syncing && state.Level == level)
                {
                    button.IsChecked = true;
                }
            };
            levels.Add((level, button));
            levelBar.Children.Add(button);
        }

        AddLevel(null, Strings.Get("AllLevels"), "Level-All");
        foreach (var l in catalog.Levels)
        {
            AddLevel(l.Level, LevelName(l.Level), $"Level-{l.Level}");
        }

        AddLevel(0, LevelName(null), "Level-Unrated");
        var levelPicker = new Border
        {
            Child = levelBar,
            Padding = new Thickness(3),
            Style = (Style)Application.Current.Resources["PcCard"],
            CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetAutomationId(levelPicker, "LibraryLevel");
        AutomationProperties.SetName(levelPicker, Strings.Get("Level"));

        // The Filters popover: the facet and length chips; Clear turns them all off.
        var toggles = new List<(FilterChip Chip, ToggleButton Button)>();
        var popover = new StackPanel { Spacing = 6, Width = 340 };
        var clear = new HyperlinkButton { Content = Strings.Get("ClearFilters"), Padding = new Thickness(6, 2, 6, 2) };
        AutomationProperties.SetAutomationId(clear, "LibraryFiltersClear");
        clear.Click += (_, _) =>
        {
            if (state.ClearFilters())
            {
                refresh();
            }
        };
        var popoverTitle = new Grid();
        popoverTitle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        popoverTitle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        popoverTitle.Children.Add(new TextBlock { Text = Strings.Get("Filters"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(clear, 1);
        popoverTitle.Children.Add(clear);
        popover.Children.Add(popoverTitle);
        void Toggle(FilterChip chip, bool on)
        {
            if (!syncing && (chip.Tag is { } tag ? state.SetTag(tag, on) : state.SetLength(chip.Length!.Value, on)))
            {
                refresh();
            }
        }

        // A filter chip in the popover; a checked one takes the standard accent fill, like the selected level.
        void AddFacet(string label, IEnumerable<(FilterChip Chip, string Text, string Name)> values)
        {
            popover.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 0), Style = ThemeTokens.Style("PcSecondaryText") });
            var row = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
            foreach (var (chip, text, name) in values)
            {
                var button = new ToggleButton { Content = text, CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 3, 10, 4) };
                AutomationProperties.SetAutomationId(button, chip.Id);
                if (name != text)
                {
                    AutomationProperties.SetName(button, name);
                    ToolTipService.SetToolTip(button, name);
                }

                button.Checked += (_, _) => Toggle(chip, true);
                button.Unchecked += (_, _) => Toggle(chip, false);
                toggles.Add((chip, button));
                row.Children.Add(button);
            }

            popover.Children.Add(row);
        }

        foreach (var facet in catalog.Facets)
        {
            AddFacet(Strings.Pick(facet.Label.Zh, facet.Label.En), facet.Values.Select(v =>
            {
                var text = Strings.Pick(v.Value.Zh, v.Value.En);
                return (FilterChip.ForTag(v.Key), text, text);
            }));
        }

        AddFacet(Strings.Get("Length"), LengthChips.Select(c => (FilterChip.ForLength(c.Length), c.Label, c.Range)));
        var filtersText = new TextBlock();
        var filters = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = "\uE71C", FontSize = 14 }, filtersText } },
            Flyout = new Flyout { Content = popover, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight },
        };
        AutomationProperties.SetAutomationId(filters, "LibraryFilters");

        // The active filters as chips under the bar; a chip's × removes that filter only. A chip is a standard accent
        // button (accent fill, text on accent; the system highlight in high contrast), so it stands out like the
        // selected level, not by its text colour alone (ThemeTests).
        var active = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        (string Label, string Name) ChipLabel(FilterChip chip)
        {
            if (state.TagLabel(chip) is { } tag)
            {
                var text = Strings.Pick(tag.Zh, tag.En);
                return (text, text);
            }

            var length = LengthChips.First(c => c.Length == chip.Length);
            return (length.Label, length.Range);
        }

        Button ActiveChip(FilterChip chip)
        {
            var (label, name) = ChipLabel(chip);
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = label },
                        new FontIcon { Glyph = "\uE711", FontSize = 10 },
                    },
                },
                Style = (Style)Application.Current.Resources["AccentButtonStyle"],
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10, 3, 8, 4),
            };
            AutomationProperties.SetAutomationId(button, $"Chip-{chip.Id}");
            AutomationProperties.SetName(button, Strings.Format("RemoveFilter", name));
            ToolTipService.SetToolTip(button, Strings.Format("RemoveFilter", name));
            button.Click += (_, _) =>
            {
                if (state.Remove(chip))
                {
                    refresh();
                }
            };
            return button;
        }

        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true };
        AutomationProperties.SetAutomationId(list, "LibraryList");
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Style = ThemeTokens.Style("PcSecondaryText") };
        AutomationProperties.SetAutomationId(count, "LibraryCount");
        var byPiece = new Dictionary<Piece, ScoreEntry>();
        Func<Piece, DateTimeOffset?> lastPractised = _ => null;

        void Refresh()
        {
            state.Query = search.Text;
            state.Sort = (LibrarySort)Math.Max(0, sort.SelectedIndex);
            var hasUnrated = byPiece.Keys.Any(p => p.Level is null);
            if (!hasUnrated && state.Level == 0)
            {
                state.Level = null;
            }

            syncing = true;
            try
            {
                foreach (var (level, button) in levels)
                {
                    button.IsChecked = state.Level == level;
                    if (level == 0)
                    {
                        button.Visibility = hasUnrated ? Visibility.Visible : Visibility.Collapsed;
                    }
                }

                foreach (var (chip, button) in toggles)
                {
                    button.IsChecked = chip.Tag is { } tag ? state.HasTag(tag) : state.HasLength(chip.Length!.Value);
                }
            }
            finally
            {
                syncing = false;
            }

            filtersText.Text = state.ActiveCount == 0 ? Strings.Get("Filters") : Strings.Format("FiltersCount", state.ActiveCount);
            AutomationProperties.SetName(filters, filtersText.Text);
            clear.IsEnabled = state.ActiveCount > 0;
            active.Children.Clear();
            foreach (var chip in state.Chips)
            {
                active.Children.Add(ActiveChip(chip));
            }

            var shown = state.Show(byPiece.Keys, lastPractised, Strings.Chinese);
            list.Items.Clear();
            foreach (var piece in shown)
            {
                list.Items.Add(LibraryRow(piece, byPiece[piece]));
            }

            count.Text = shown.Count == 0 ? Strings.Get("NoPiecesMatch") : Strings.Format("PiecesCount", shown.Count, byPiece.Count);
        }

        refresh = Refresh;
        search.TextChanged += (_, _) => refresh();
        sort.SelectionChanged += (_, _) => refresh();
        var open = new Button { Content = Strings.Get("Open"), Style = (Style)Application.Current.Resources["AccentButtonStyle"], IsEnabled = false };
        AutomationProperties.SetAutomationId(open, "LibraryOpen");
        AutomationProperties.SetName(open, Strings.Get("OpenSelectedPiece"));
        // docs/ux.md Library: a "+" menu for import (MusicXML, image/PDF through OMR).
        var importMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var importXml = new MenuFlyoutItem { Text = ImportItem.Text, Icon = new FontIcon { Glyph = "\uE8E5" } };
        AutomationProperties.SetAutomationId(importXml, "LibraryImport");
        importXml.Click += OnImport;
        var importOmr = new MenuFlyoutItem { Text = OmrImportItem.Text };
        AutomationProperties.SetAutomationId(importOmr, "LibraryOmrImport");
        importOmr.Click += OnOmrImport;
        importMenu.Items.Add(importXml);
        importMenu.Items.Add(importOmr);
        importMenu.Opening += (_, _) => importXml.IsEnabled = importOmr.IsEnabled = ImportItem.IsEnabled;
        var add = new Button { Content = new FontIcon { Glyph = "\uE710", FontSize = 14 }, Flyout = importMenu, Padding = new Thickness(10, 7, 10, 7) };
        AutomationProperties.SetAutomationId(add, "LibraryAdd");
        AutomationProperties.SetName(add, Strings.Get("AddScore"));
        ToolTipService.SetToolTip(add, Strings.Get("AddScore"));
        list.SelectionChanged += (_, _) => open.IsEnabled = list.SelectedItem is not null;
        list.ItemClick += (_, a) =>
        {
            if ((a.ClickedItem as FrameworkElement)?.Tag is ScoreEntry chosen)
            {
                OpenDetail(chosen);
            }
        };
        open.Click += (_, _) =>
        {
            if ((list.SelectedItem as FrameworkElement)?.Tag is ScoreEntry chosen)
            {
                OpenDetail(chosen);
            }
        };

        // docs/ux.md "Library (layout)": search, Filters and sort in the bar; under it the level picker, then the active
        // chips and count. When the search box and the buttons do not fit side by side, the buttons go under the search
        // box and wrap, so nothing in the bar is clipped in a narrow window.
        var buttons = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
        foreach (var control in new FrameworkElement[] { filters, sort, add, open })
        {
            control.VerticalAlignment = VerticalAlignment.Stretch;
            buttons.Children.Add(control);
        }

        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        header.Children.Add(search);
        Grid.SetColumn(buttons, 1);
        header.Children.Add(buttons);
        header.SizeChanged += (_, e) =>
        {
            var wanted = buttons.Children.Sum(c => c.DesiredSize.Width) + (buttons.HorizontalSpacing * (buttons.Children.Count - 1));
            var narrow = e.NewSize.Width < SearchMinWidth + header.ColumnSpacing + wanted;
            Grid.SetRow(buttons, narrow ? 1 : 0);
            Grid.SetColumn(buttons, narrow ? 0 : 1);
            Grid.SetColumnSpan(buttons, narrow ? 2 : 1);
            Grid.SetColumnSpan(search, narrow ? 2 : 1);
            header.RowSpacing = narrow ? 8 : 0;
        };

        var filterBar = new WrapPanel { HorizontalSpacing = 12, VerticalSpacing = 8, Children = { active, count } };
        var page = new Grid { RowSpacing = 12, Padding = new Thickness(24, 8, 24, 16) };
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) })
        {
            page.RowDefinitions.Add(new RowDefinition { Height = height });
        }

        page.Children.Add(header);
        Grid.SetRow(levelPicker, 1);
        page.Children.Add(levelPicker);
        Grid.SetRow(filterBar, 2);
        page.Children.Add(filterBar);
        Grid.SetRow(list, 3);
        page.Children.Add(list);
        LibraryPage.Children.Clear();
        // Narrow windows: the wrapped bar can fill the height, so the page scrolls vertically (never sideways) with the list.
        list.MinHeight = 320;
        LibraryPage.Children.Add(new ScrollViewer
        {
            Content = page,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });
        _refreshLibrary = () =>
        {
            byPiece = Scores.ToDictionary(s => s.Piece);
            lastPractised = LastPractised();
            refresh();
        };
    }

    /// <summary>A list row: English title large, Chinese under it, the composer, and level, key, metre and length.</summary>
    private StackPanel LibraryRow(Piece piece, ScoreEntry entry)
    {
        var panel = new StackPanel { Spacing = 1, Padding = new Thickness(0, 4, 0, 6), Tag = entry };
        panel.Children.Add(new TextBlock { Text = piece.Title.En, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        if (piece.Title.Zh != piece.Title.En)
        {
            panel.Children.Add(new TextBlock { Text = piece.Title.Zh, Style = ThemeTokens.Style("PcSecondaryText") });
        }

        var composer = piece.Composer.En.Length == 0 ? "" : piece.Composer.Zh.Length > 0 && piece.Composer.Zh != piece.Composer.En
            ? $"{piece.Composer.En} · {piece.Composer.Zh}" : piece.Composer.En;
        var parts = new List<string> { LevelName(piece.Level) };
        parts.AddRange(new[] { Reports.KeyName(piece.Key), piece.Metre }.Where(p => p.Length > 0));
        if (!entry.Imported || piece.DurationSeconds > 0)
        {
            parts.Add(LengthName(piece.Length));
        }

        if (entry.Imported || piece.Source == "private")
        {
            parts.Add(entry.Imported ? Strings.Get("Imported") : Strings.Get("Private"));
        }

        var details = string.Join(" · ", parts);
        panel.Children.Add(new TextBlock { Text = composer.Length > 0 ? $"{composer}   ·   {details}" : details, FontSize = 12, Style = ThemeTokens.Style("PcSecondaryText") });
        AutomationProperties.SetName(panel, $"{entry.Both} — {(composer.Length > 0 ? composer + " — " : "")}{details}");
        return panel;
    }

    /// <summary>The library's pieces: every entry but the scales (docs/ux.md Scales), which only show in History.</summary>
    private IEnumerable<ScoreEntry> Scores => ScoreBox.Items.OfType<ScoreEntry>().Where(s => !IsScale(s));
}
