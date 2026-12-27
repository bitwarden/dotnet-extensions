namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Pages a query by offset, and counts the whole collection only when the page's rows do not settle the
/// total.
/// </summary>
public static class OffsetQueryable
{
    /// <summary>
    /// Takes the page from a query that is already filtered and ordered.
    /// </summary>
    /// <typeparam name="TEntity">The row being paged.</typeparam>
    /// <param name="ordered">The query, in the order it pages in.</param>
    /// <param name="page">The page asked for.</param>
    /// <returns>The query to materialise.</returns>
    public static IQueryable<TEntity> Page<TEntity>(this IQueryable<TEntity> ordered, Page page)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        ArgumentNullException.ThrowIfNull(page);

        return ordered.Skip(page.Skip).Take(page.Size);
    }

    /// <summary>
    /// The total, when the rows a page came back with settle it; null when only a count can.
    /// </summary>
    /// <param name="page">The page asked for.</param>
    /// <param name="returned">The number of rows it came back with.</param>
    /// <param name="atMost">The most rows the query can match, when a key the schema enforces guarantees it.</param>
    /// <returns>The rows before the page plus the rows on it, or null.</returns>
    /// <exception cref="ArgumentOutOfRangeException">More rows came back than the page holds.</exception>
    public static int? TotalFrom(this Page page, int returned, int? atMost = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentOutOfRangeException.ThrowIfNegative(returned);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(returned, page.Size);

        var reached = page.Skip + returned;

        var isShortPage = returned < page.Size;

        // An empty page past the first says only that the collection ends somewhere before it.
        var isFirstOrNonEmptyPage = returned > 0 || page.Number == 1;

        if (isShortPage && isFirstOrNonEmptyPage)
        {
            return reached;
        }

        // A full page that reaches the bound holds the last row there can be.
        return returned > 0 && reached >= atMost ? reached : null;
    }

    /// <summary>
    /// The total for a page, counting the collection only when the page's rows do not settle it.
    /// </summary>
    /// <param name="page">The page asked for.</param>
    /// <param name="returned">The number of rows it came back with.</param>
    /// <param name="count">Counts the whole collection: the query the page was taken from.</param>
    /// <param name="cancellationToken">Cancels the count.</param>
    /// <param name="atMost">The most rows the query can match, when a key guarantees it (see <see cref="TotalFrom"/>).</param>
    /// <returns>The total across every page.</returns>
    public static async Task<int> TotalAsync(
        this Page page,
        int returned,
        Func<CancellationToken, Task<int>> count,
        CancellationToken cancellationToken = default,
        int? atMost = null)
    {
        ArgumentNullException.ThrowIfNull(count);

        return page.TotalFrom(returned, atMost) ?? await count(cancellationToken);
    }

    /// <summary>
    /// Publishes the rows <see cref="Page{TEntity}"/>'s query returned, with the total, counting
    /// the collection only when the rows do not settle it.
    /// </summary>
    /// <typeparam name="TRow">The row read.</typeparam>
    /// <typeparam name="TResource">The resource the page publishes.</typeparam>
    /// <param name="rows">The rows the page's query returned.</param>
    /// <param name="page">The page asked for.</param>
    /// <param name="map">Turns a row into what the page publishes.</param>
    /// <param name="count">Counts the whole collection: the query the page was taken from.</param>
    /// <param name="cancellationToken">Cancels the count.</param>
    /// <param name="atMost">The most rows the query can match, when a key guarantees it (see <see cref="TotalFrom"/>).</param>
    /// <returns>The page and its total.</returns>
    public static async Task<Paged<TResource>> ToPagedAsync<TRow, TResource>(
        this IReadOnlyList<TRow> rows,
        Page page,
        Func<TRow, TResource> map,
        Func<CancellationToken, Task<int>> count,
        CancellationToken cancellationToken = default,
        int? atMost = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(map);

        var total = await page.TotalAsync(rows.Count, count, cancellationToken, atMost);

        return new Paged<TResource>([.. rows.Select(map)], total);
    }

    /// <summary>
    /// Takes a page from a collection already in memory, whose size is known without counting.
    /// </summary>
    /// <typeparam name="T">The resource.</typeparam>
    /// <param name="all">The whole collection, in the order it pages in.</param>
    /// <param name="page">The page asked for.</param>
    /// <returns>The page and its total.</returns>
    public static Paged<T> ToPaged<T>(this IReadOnlyCollection<T> all, Page page)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(page);

        return new Paged<T>([.. all.Skip(page.Skip).Take(page.Size)], all.Count);
    }
}
