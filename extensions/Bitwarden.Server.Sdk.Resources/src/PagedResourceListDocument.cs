using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// One page of a collection, with links to the other pages.
/// </summary>
/// <typeparam name="T">The resource.</typeparam>
public sealed record PagedResourceListDocument<T> : ISparseDocument, Endpoints.IDeferredLinks where T : Resource
{
    /// <summary>
    /// The resources on this page.
    /// </summary>
    public required IReadOnlyList<T> Data { get; init; }

    /// <summary>
    /// The attributes a sparse fieldset asked for, or null for every one.
    /// </summary>
    /// <remarks>
    /// Not written to the document.
    /// </remarks>
    [JsonIgnore]
    public IReadOnlySet<string>? Fields { get; init; }

    /// <summary>
    /// Anything about the response that is not one of the resources in it.
    /// </summary>
    /// <remarks>
    /// Carries <c>pageCount</c>, <c>pageNumber</c>, <c>pageSize</c> and <c>totalCount</c>, the number of
    /// resources across every page.
    /// </remarks>
    [ReadOnly]
    public IDictionary<string, object?>? Meta { get; init; }

    /// <summary>
    /// Links to the other pages of the collection.
    /// </summary>
    [ReadOnly]
    public PageLinks? Links { get; init; }

    /// <summary>
    /// The page this answers and the last page there is, until the links are built from the request.
    /// </summary>
    [JsonIgnore]
    internal (Querying.Page Requested, int Last)? PendingLinks { get; init; }

    /// <inheritdoc />
    object Endpoints.IDeferredLinks.WithLinks(Microsoft.AspNetCore.Http.HttpRequest request) =>
        PendingLinks is { } pending
            ? this with { Links = Endpoints.PageLinkBuilder.Links(request, pending.Requested, pending.Last), PendingLinks = null }
            : this;
}
