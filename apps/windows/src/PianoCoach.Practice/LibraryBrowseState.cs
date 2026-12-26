namespace PianoCoach.Practice;

/// <summary>
/// An active Library filter, shown as a removable chip under the search bar: one tag of a facet, or one length.
/// <see cref="Id"/> is the same as the filter's toggle in the Filters popover ("Tag-japan", "Length-Short").
/// </summary>
public sealed record FilterChip(string Id, string? Tag, PieceLength? Length)
{
    public static FilterChip ForTag(string tag) => new($"Tag-{tag}", tag, null);

    public static FilterChip ForLength(PieceLength length) => new($"Length-{length}", null, length);
}

/// <summary>
/// What the Library shows (docs/ux.md "Library (layout)"): the level picked in the level picker, the facet and length
/// filters picked in the Filters popover (counted on its button and listed as removable chips), the search and the sort.
/// </summary>
public sealed class LibraryBrowseState
{
    private readonly Catalog _catalog;
    private readonly HashSet<string> _tags = [];
    private readonly HashSet<PieceLength> _lengths = [];

    public LibraryBrowseState(Catalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>The level picked: null for all, 0 for unrated, otherwise 1–6.</summary>
    public int? Level { get; set; }

    public string Query { get; set; } = "";

    public LibrarySort Sort { get; set; }

    /// <summary>How many facet and length filters are on: the count on the Filters button.</summary>
    public int ActiveCount => _tags.Count + _lengths.Count;

    /// <summary>The active filters in the popover's order: facets and their tags in catalog order, then lengths.</summary>
    public IReadOnlyList<FilterChip> Chips =>
    [
        .. _catalog.Facets.SelectMany(f => f.Values).Where(v => _tags.Contains(v.Key)).Select(v => FilterChip.ForTag(v.Key)),
        .. Enum.GetValues<PieceLength>().Where(_lengths.Contains).Select(FilterChip.ForLength),
    ];

    /// <summary>The filter for <see cref="LibraryBrowse.Apply"/>.</summary>
    public LibraryFilter Filter => new(Level, [.. _tags], [.. _lengths], Query);

    public bool HasTag(string tag) => _tags.Contains(tag);

    public bool HasLength(PieceLength length) => _lengths.Contains(length);

    /// <summary>Turns a tag of the catalog's vocabulary on or off; returns whether that changed anything.</summary>
    public bool SetTag(string tag, bool on)
    {
        if (!_catalog.FacetOf.ContainsKey(tag))
        {
            throw new ArgumentException($"\"{tag}\" is not a tag of the catalog.", nameof(tag));
        }

        return on ? _tags.Add(tag) : _tags.Remove(tag);
    }

    /// <summary>Turns a length on or off; returns whether that changed anything.</summary>
    public bool SetLength(PieceLength length, bool on) => on ? _lengths.Add(length) : _lengths.Remove(length);

    /// <summary>Removes one active filter (its chip's ×); returns whether it was on.</summary>
    public bool Remove(FilterChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return chip.Tag is { } tag ? _tags.Remove(tag) : chip.Length is { } length && _lengths.Remove(length);
    }

    /// <summary>The popover's Clear: every facet and length filter off; the level, search and sort stay.</summary>
    public bool ClearFilters()
    {
        var any = ActiveCount > 0;
        _tags.Clear();
        _lengths.Clear();
        return any;
    }

    /// <summary>The tag's label from the catalog, or null for a length chip.</summary>
    public Bilingual? TagLabel(FilterChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return chip.Tag is { } tag
            ? _catalog.Facets.SelectMany(f => f.Values).FirstOrDefault(v => v.Key == tag).Value
            : null;
    }

    /// <summary>The pieces to list: filtered, searched and sorted (titles in the app's language when <paramref name="chinese"/>).</summary>
    public IReadOnlyList<Piece> Show(IEnumerable<Piece> pieces, Func<Piece, DateTimeOffset?> lastPractised, bool chinese = false) =>
        [.. LibraryBrowse.Sort(LibraryBrowse.Apply(_catalog, pieces, Filter), Sort, lastPractised, chinese)];
}
