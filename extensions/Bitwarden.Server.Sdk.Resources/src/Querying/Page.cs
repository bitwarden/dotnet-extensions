namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Which slice of a collection a caller asked for.
/// </summary>
/// <remarks>
/// <para>
/// Built from two parameters the operation declares, <see cref="PageNumber"/> and <see cref="PageSize"/>:
/// </para>
/// <code>
/// public async Task&lt;PagedResourceListDocument&lt;User&gt;&gt; ListUsers(
///     PageNumber pageNumber = default,
///     PageSize pageSize = default,
///     CancellationToken cancellationToken = default)
/// {
///     var page = new Page { Number = pageNumber, Size = pageSize };
/// </code>
/// <para>
/// For a collection a caller browses, where a total and a jump to a numbered page are wanted. A large
/// collection that is written to while it is read, such as an event log, pages by <see cref="CursorPage"/>.
/// </para>
/// <para>
/// An operation that declares a maximum of its own with <see cref="MaximumPageSizeAttribute"/> builds
/// its page with <see cref="Page(PageNumber, PageSize)"/>, which carries that maximum; one built with
/// an initializer alone holds at most <see cref="MaximumSize"/>:
/// </para>
/// <code>
/// [MaximumPageSize(1000)] PageSize pageSize = default,
/// ...
/// var page = new Page(pageNumber, pageSize);
/// </code>
/// </remarks>
public sealed record Page
{
    /// <summary>
    /// How many resources a page holds when a caller does not say.
    /// </summary>
    public const int DefaultSize = 50;

    /// <summary>
    /// The most a caller may ask for at once, unless the operation declares a maximum of its own
    /// with <see cref="MaximumPageSizeAttribute"/>.
    /// </summary>
    /// <remarks>
    /// A larger size is lowered to this rather than refused.
    /// </remarks>
    public const int MaximumSize = 200;

    /// <summary>
    /// The farthest page a caller may ask for at <see cref="MaximumSize"/>.
    /// </summary>
    internal const int MaximumNumber = int.MaxValue / MaximumSize;

    private readonly int _number = 1;
    private readonly int _size = DefaultSize;

    /// <summary>
    /// The first page, of <see cref="DefaultSize"/>, holding at most <see cref="MaximumSize"/>.
    /// </summary>
    public Page()
    {
    }

    /// <summary>
    /// The page a caller asked for, holding at most the maximum the operation declares.
    /// </summary>
    /// <param name="number">The page, from one.</param>
    /// <param name="size">How many it holds, with the operation's maximum (<see cref="PageSize.Maximum"/>).</param>
    /// <exception cref="InvalidQueryException">The number is less than one or past the farthest page, or the size is less than one.</exception>
    public Page(PageNumber number, PageSize size)
    {
        SizeLimit = size.Maximum;
        Number = number;
        Size = size;
    }

    /// <summary>
    /// The most this page may hold: <see cref="MaximumSize"/>, or the maximum the operation declares
    /// when the page is built with <see cref="Page(PageNumber, PageSize)"/>.
    /// </summary>
    public int SizeLimit { get; } = MaximumSize;

    /// <summary>
    /// The page being asked for, from one.
    /// </summary>
    /// <exception cref="InvalidQueryException">The number is less than one, or past the farthest page.</exception>
    public int Number
    {
        get => _number;

        init => _number = value >= 1 && value <= FarthestNumber(SizeLimit)
            ? value
            : throw PastTheLast(value.ToString(), SizeLimit, value >= 1);
    }

    /// <summary>
    /// How many resources the page holds: at most <see cref="SizeLimit"/>.
    /// </summary>
    /// <exception cref="InvalidQueryException">The size is less than one.</exception>
    public int Size
    {
        get => _size;

        init => _size = value >= 1
            ? Math.Min(value, SizeLimit)
            : throw new InvalidQueryException("page[size]", value.ToString());
    }

    /// <summary>
    /// How many resources to skip to reach this page.
    /// </summary>
    public int Skip => (Number - 1) * Size;

    /// <summary>
    /// The farthest page a caller may ask for when a page holds up to <paramref name="sizeLimit"/>:
    /// the last whose rows, at that size, can still be counted in an <see cref="int"/>.
    /// </summary>
    /// <remarks>
    /// Keeps <see cref="Skip"/> from overflowing into a negative offset.
    /// </remarks>
    internal static int FarthestNumber(int sizeLimit) => int.MaxValue / sizeLimit;

    /// <summary>
    /// Refuses a page number, saying how far a caller may go when that is what was wrong.
    /// </summary>
    internal static InvalidQueryException PastTheLast(string value, int sizeLimit, bool tooFar) =>
        tooFar
            ? new InvalidQueryException(PageNumber.Parameter, value, $"must be a whole number from 1 to {FarthestNumber(sizeLimit)}")
            : new InvalidQueryException(PageNumber.Parameter, value);
}
