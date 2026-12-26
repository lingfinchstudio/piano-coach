using PianoCoach.Practice;

namespace PianoCoach.Tests;

/// <summary>The Library's filters popover, chips and sort (docs/ux.md "Library (layout)", backlog UX-6) on the shared catalog.</summary>
public class LibraryBrowseStateTests
{
    private static readonly Catalog Catalog = Catalog.Load(Path.Combine(FixtureTests.FixturesDir, "library", "catalog.json"));

    private static string[] Ids(IEnumerable<Piece> pieces) => [.. pieces.Select(p => p.Id)];

    private static string[] Show(LibraryBrowseState state) => Ids(state.Show(Catalog.Pieces, _ => null));

    [Fact]
    public void PeriodAndLevelNarrowTheListAndShowChips()
    {
        var state = new LibraryBrowseState(Catalog) { Level = 2 };
        Assert.True(state.SetTag("baroque", true));
        Assert.True(state.SetTag("romantic", true));

        Assert.Equal(2, state.ActiveCount);
        Assert.Equal(["Tag-baroque", "Tag-romantic"], state.Chips.Select(c => c.Id));
        var shown = Show(state);
        Assert.Equal(["brahms-lullaby", "canon-in-d-easy", "farewell", "minuet-in-g-easy", "silent-night"], shown.Order());
        Assert.All(state.Show(Catalog.Pieces, _ => null), p => Assert.Equal(2, p.Level));
    }

    [Fact]
    public void RemovingAChipDropsOnlyThatFilter()
    {
        var state = new LibraryBrowseState(Catalog) { Level = 2 };
        state.SetTag("baroque", true);
        state.SetTag("romantic", true);
        state.SetLength(PieceLength.Short, true);

        Assert.True(state.Remove(state.Chips[0]));

        Assert.Equal(["Tag-romantic", "Length-Short"], state.Chips.Select(c => c.Id));
        Assert.False(state.HasTag("baroque"));
        Assert.True(state.HasTag("romantic"));
        Assert.Equal(2, state.Level);
        Assert.False(state.Remove(FilterChip.ForTag("baroque")));
        Assert.DoesNotContain("minuet-in-g-easy", Show(state));
    }

    [Fact]
    public void ChipsFollowThePopoverOrderNotTheClickOrder()
    {
        var state = new LibraryBrowseState(Catalog);
        state.SetLength(PieceLength.Long, true);
        state.SetTag("china", true);
        state.SetTag("folk", true);
        state.SetTag("classical", true);
        state.SetLength(PieceLength.Short, true);

        Assert.Equal(["Tag-classical", "Tag-folk", "Tag-china", "Length-Short", "Length-Long"], state.Chips.Select(c => c.Id));
        Assert.Equal(5, state.ActiveCount);
    }

    [Fact]
    public void ChipsNameTheirTagInBothLanguages()
    {
        var state = new LibraryBrowseState(Catalog);
        Assert.Equal(new Bilingual("中国", "China"), state.TagLabel(FilterChip.ForTag("china")));
        Assert.Null(state.TagLabel(FilterChip.ForLength(PieceLength.Medium)));
    }

    [Fact]
    public void ClearTurnsOffTheFiltersButKeepsLevelSearchAndSort()
    {
        var state = new LibraryBrowseState(Catalog) { Level = 4, Query = "chopin", Sort = LibrarySort.Title };
        state.SetTag("romantic", true);
        state.SetLength(PieceLength.Long, true);

        Assert.True(state.ClearFilters());

        Assert.Empty(state.Chips);
        Assert.Equal(0, state.ActiveCount);
        Assert.Equal((4, "chopin", LibrarySort.Title), (state.Level, state.Query, state.Sort));
        Assert.False(state.ClearFilters());
    }

    [Fact]
    public void SettingATagTwiceChangesNothing()
    {
        var state = new LibraryBrowseState(Catalog);
        Assert.True(state.SetTag("japan", true));
        Assert.False(state.SetTag("japan", true));
        Assert.True(state.SetTag("japan", false));
        Assert.False(state.SetTag("japan", false));
        Assert.Throws<ArgumentException>(() => state.SetTag("not-a-tag", true));
    }

    [Fact]
    public void SortOrdersTheFilteredPieces()
    {
        var state = new LibraryBrowseState(Catalog) { Level = 2, Sort = LibrarySort.Title };
        state.SetTag("romantic", true);

        var titles = state.Show(Catalog.Pieces, _ => null).Select(p => p.Title.En).ToList();
        Assert.Equal(titles.Order(StringComparer.InvariantCultureIgnoreCase), titles);

        var practised = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        state.Sort = LibrarySort.Recent;
        var recent = state.Show(Catalog.Pieces, p => p.Id == "silent-night" ? practised : null);
        Assert.Equal("silent-night", recent[0].Id);
    }

    [Fact]
    public void SearchStillFindsPinyinInitialsWithFiltersOn()
    {
        var state = new LibraryBrowseState(Catalog) { Query = "mlh" };
        Assert.Equal(["jasmine-flower"], Show(state));

        state.SetTag("china", true);
        state.Level = 2;
        Assert.Equal(["jasmine-flower"], Show(state));

        state.SetTag("japan", false);
        state.SetTag("baroque", true);
        Assert.Empty(Show(state));
    }

    [Fact]
    public void UnratedLevelShowsOnlyImportedPiecesWithoutALevel()
    {
        var imported = Piece.Imported("mine", "Mine", "mine.musicxml");
        var state = new LibraryBrowseState(Catalog) { Level = 0 };
        Assert.Equal(["mine"], Ids(state.Show([.. Catalog.Pieces, imported], _ => null)));
    }
}
