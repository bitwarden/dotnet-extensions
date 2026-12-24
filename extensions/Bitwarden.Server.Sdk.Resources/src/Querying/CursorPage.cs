namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Which slice of a collection a caller asked for, by position rather than by number.
/// </summary>
/// <remarks>
/// <para>
/// For a collection too large or too fast-moving for <see cref="Page"/>, such as an event log. Each page
/// starts after the last row the caller saw, so it stays quick at any depth and rows written meanwhile do
/// not shift it.
/// </para>
/// <para>
/// It has no total and cannot jump to a numbered page.
/// </para>
/// <para>
/// Declared as two parameters, as <see cref="Page"/> is:
/// </para>
/// <code>
/// public async Task&lt;CursorPagedResourceListDocument&lt;Event&gt;&gt; ListEvents(
///     PageSize pageSize = default,
///     PageAfter pageAfter = default,
///     CancellationToken cancellationToken = default)
/// {
///     var page = new CursorPage { Size = pageSize, After = pageAfter };
/// </code>
/// <para>
/// An operation that declares a maximum of its own with <see cref="MaximumPageSizeAttribute"/> builds
/// its page with <see cref="CursorPage(PageSize)"/>: <c>new CursorPage(pageSize) { After = pageAfter }</c>.
/// </para>
/// </remarks>
public sealed record CursorPage
{
    private readonly int _size = Page.DefaultSize;

    /// <summary>
    /// The first page, of <see cref="Page.DefaultSize"/>, holding at most <see cref="Page.MaximumSize"/>.
    /// </summary>
    public CursorPage()
    {
    }

    /// <summary>
    /// A page of the size a caller asked for, holding at most the maximum the operation declares.
    /// </summary>
    /// <param name="size">How many it holds, with the operation's maximum (<see cref="PageSize.Maximum"/>).</param>
    /// <exception cref="InvalidQueryException">The size is less than one.</exception>
    public CursorPage(PageSize size)
    {
        SizeLimit = size.Maximum;
        Size = size;
    }

    /// <summary>
    /// The most this page may hold: <see cref="Page.MaximumSize"/>, or the maximum the operation declares
    /// when the page is built with <see cref="CursorPage(PageSize)"/>.
    /// </summary>
    public int SizeLimit { get; } = Page.MaximumSize;

    /// <summary>
    /// How many resources the page holds.
    /// </summary>
    /// <remarks>
    /// A larger size is lowered to <see cref="SizeLimit"/>.
    /// </remarks>
    /// <exception cref="InvalidQueryException">The size is less than one.</exception>
    public int Size
    {
        get => _size;

        init => _size = value >= 1
            ? Math.Min(value, SizeLimit)
            : throw new InvalidQueryException("page[size]", value.ToString());
    }

    /// <summary>
    /// The cursor the previous page handed out, or null for the first page.
    /// </summary>
    /// <remarks>
    /// Opaque to the caller, but not signed: it holds the sort values of the last row in plain base64 JSON,
    /// so a caller can read one or write its own. One that does not decode, or names a different sort, is
    /// refused.
    /// </remarks>
    public string? After { get; init; }
}
