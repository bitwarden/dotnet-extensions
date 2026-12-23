namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// A page of a collection paged by cursor, with where the next page starts.
/// </summary>
/// <typeparam name="T">The resource.</typeparam>
/// <remarks>
/// Carries no links and no total count.
/// </remarks>
public sealed record CursorPagedResourceListDocument<T> where T : Resource
{
    /// <summary>
    /// The resources on this page.
    /// </summary>
    public required IReadOnlyList<T> Data { get; init; }

    /// <summary>
    /// Anything about the response that is not one of the resources in it.
    /// </summary>
    /// <remarks>
    /// Carries <c>pageSize</c>, <c>hasMore</c>, and, only when more follow, <c>cursor</c>: the
    /// value to send as <c>page[after]</c> for the next page.
    /// </remarks>
    [ReadOnly]
    public IDictionary<string, object?>? Meta { get; init; }
}
