
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Builds the response documents of the standard operations.
/// </summary>
public static class StandardResponses
{
    /// <summary>
    /// Builds the response to a create.
    /// </summary>
    /// <param name="resource">The resource that was created, including its assigned ID.</param>
    /// <param name="location">
    /// Where the created resource can be read. Omitted, it is the request's path followed by the resource's ID.
    /// </param>
    /// <param name="meta">Anything about the response that is not part of the resource.</param>
    /// <returns>The response document.</returns>
    public static ResourceDocument<T> CreateResponse<T>(
        T resource,
        string? location = null,
        IDictionary<string, object?>? meta = null)
        where T : Resource =>
        new() { Data = resource, Meta = meta, Location = string.IsNullOrEmpty(location) ? null : location };

    /// <summary>
    /// Builds the response to a read of a page of resources.
    /// </summary>
    /// <param name="page">The resources found, and how many there are in all.</param>
    /// <param name="requested">The page the caller asked for.</param>
    /// <param name="meta">Anything about the response that is not part of the resources.</param>
    /// <returns>The response document. Its links to the other pages are added when it is written.</returns>
    public static PagedResourceListDocument<T> ReadManyResponse<T>(
        Paged<T> page,
        Page requested,
        IDictionary<string, object?>? meta = null)
        where T : Resource
        => ReadManyResponse(page, requested, default(Fields<T>), meta);

    /// <summary>
    /// Builds the response to a read of a page of resources, each with only the attributes asked for.
    /// </summary>
    /// <param name="page">The resources found, and how many there are in all.</param>
    /// <param name="requested">The page the caller asked for.</param>
    /// <param name="fields">The caller's sparse fieldset: every attribute when they sent none.</param>
    /// <param name="meta">Anything about the response that is not part of the resources.</param>
    /// <returns>The response document. Its links to the other pages are added when it is written.</returns>
    public static PagedResourceListDocument<T> ReadManyResponse<T>(
        Paged<T> page,
        Page requested,
        Fields<T> fields,
        IDictionary<string, object?>? meta = null)
        where T : Resource
    {
        ArgumentNullException.ThrowIfNull(requested);

        // An empty collection has one empty page, which the last link points at.
        var last = Math.Max(1, (int)Math.Ceiling(page.Total / (double)requested.Size));

        var combined = CopyOf(meta);
        combined["pageCount"] = last;
        combined["pageNumber"] = requested.Number;
        combined["pageSize"] = requested.Size;
        combined["totalCount"] = page.Total;

        return new PagedResourceListDocument<T>
        {
            Data = page.Items,
            Fields = fields.Names,
            Meta = combined,
            PendingLinks = (requested, last),
        };
    }

    /// <summary>
    /// Builds the response to a read of a page of resources paged by cursor.
    /// </summary>
    /// <param name="page">The resources on the page, and where the next one starts.</param>
    /// <param name="requested">The page the caller asked for.</param>
    /// <param name="meta">Anything else about the response that is not part of the resources.</param>
    /// <returns>The response document. Its meta has a <c>cursor</c> only when more resources follow.</returns>
    public static CursorPagedResourceListDocument<T> ReadManyResponse<T>(
        CursorPaged<T> page,
        CursorPage requested,
        IDictionary<string, object?>? meta = null)
        where T : Resource
    {
        ArgumentNullException.ThrowIfNull(requested);

        var combined = CopyOf(meta);
        combined["pageSize"] = requested.Size;
        combined["hasMore"] = page.HasMore;

        if (page.Cursor is { } cursor)
        {
            combined["cursor"] = cursor;
        }

        return new CursorPagedResourceListDocument<T> { Data = page.Items, Meta = combined };
    }

    /// <summary>
    /// Builds the response to a read of one resource.
    /// </summary>
    /// <param name="resource">The resource that was read.</param>
    /// <param name="meta">Anything about the response that is not part of the resource.</param>
    /// <returns>The response document.</returns>
    public static ResourceDocument<T> ReadOneResponse<T>(T resource, IDictionary<string, object?>? meta = null)
        where T : Resource
        => new() { Data = resource, Meta = meta };

    /// <summary>
    /// Builds the response to a read of one resource, with only the attributes asked for.
    /// </summary>
    /// <param name="resource">The resource that was read.</param>
    /// <param name="fields">The caller's sparse fieldset: every attribute when they sent none.</param>
    /// <param name="meta">Anything about the response that is not part of the resource.</param>
    /// <returns>The response document, which leaves out every attribute not in <paramref name="fields"/>.</returns>
    public static ResourceDocument<T> ReadOneResponse<T>(T resource, Fields<T> fields, IDictionary<string, object?>? meta = null)
        where T : Resource
        => new() { Data = resource, Meta = meta, Fields = fields.Names };

    /// <summary>
    /// Builds the response to a read of many resources.
    /// </summary>
    /// <param name="resources">The resources that were read. Empty is a valid answer, not a <c>404</c>.</param>
    /// <param name="meta">Anything about the response that is not part of the resources.</param>
    /// <returns>The response document.</returns>
    public static ResourceListDocument<T> ReadManyResponse<T>(
        IReadOnlyList<T> resources,
        IDictionary<string, object?>? meta = null)
        where T : Resource
        => new() { Data = resources, Meta = meta };

    /// <summary>
    /// Builds the response to an action that returns the resource it acted on.
    /// </summary>
    /// <param name="resource">The resource as it now stands, after the action.</param>
    /// <param name="meta">Anything about the response that is not part of the resource.</param>
    /// <returns>The response document.</returns>
    public static ResourceDocument<T> ActionResponse<T>(T resource, IDictionary<string, object?>? meta = null)
        where T : Resource
        => new() { Data = resource, Meta = meta };

    /// <summary>
    /// Builds the response to an update.
    /// </summary>
    /// <param name="resource">The resource as it now stands, after the update.</param>
    /// <param name="meta">Anything about the response that is not part of the resource.</param>
    /// <returns>The response document.</returns>
    public static ResourceDocument<T> UpdateResponse<T>(T resource, IDictionary<string, object?>? meta = null)
        where T : Resource
        => new() { Data = resource, Meta = meta };

    private static Dictionary<string, object?> CopyOf(IDictionary<string, object?>? meta) =>
        meta is null ? [] : new Dictionary<string, object?>(meta);
}
