namespace SaigonBite.Core.Catalog;

/// <summary>
/// Which slice of a long list one page shows (admin lists). Pure arithmetic: a page number that is missing, zero, negative or past
/// the end is pulled back into range instead of failing, so a stale bookmark or a hand-edited URL still shows a real page.
/// </summary>
public sealed record PageWindow(int Page, int PageSize, int TotalItems)
{
    public int TotalPages => Math.Max(1, (TotalItems + PageSize - 1) / PageSize);
    public int Skip => (Page - 1) * PageSize;
    public bool HasPrevious => Page > 1;
    public bool HasNext => Page < TotalPages;

    /// <summary>1-based position of the first and last row on this page ("11-20 of 34"); both 0 when the list is empty.</summary>
    public int FirstItem => TotalItems == 0 ? 0 : Skip + 1;
    public int LastItem => Math.Min(TotalItems, Skip + PageSize);

    public static PageWindow For(int totalItems, int? requestedPage, int pageSize)
    {
        if (pageSize < 1) throw new ArgumentOutOfRangeException(nameof(pageSize), "A page holds at least one row.");
        var total = Math.Max(0, totalItems);
        var pages = Math.Max(1, (total + pageSize - 1) / pageSize);
        return new PageWindow(Math.Clamp(requestedPage ?? 1, 1, pages), pageSize, total);
    }

    /// <summary>The page numbers to show as links: the current page and up to <paramref name="span"/> on each side.</summary>
    public IReadOnlyList<int> Numbers(int span = 2) =>
        Enumerable.Range(Math.Max(1, Page - span), Math.Min(TotalPages, Page + span) - Math.Max(1, Page - span) + 1).ToList();

    public IReadOnlyList<T> Slice<T>(IReadOnlyList<T> all) => all.Skip(Skip).Take(PageSize).ToList();
}
