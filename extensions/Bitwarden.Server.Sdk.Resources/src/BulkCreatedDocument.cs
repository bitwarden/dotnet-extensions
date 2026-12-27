using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// The resources a bulk create made, in request order.
/// </summary>
/// <typeparam name="T">The resource.</typeparam>
public sealed record BulkCreatedDocument<T> where T : Resource
{
    /// <summary>
    /// The created resources, in request order.
    /// </summary>
    public required IReadOnlyList<T> Data { get; init; }

    /// <summary>
    /// The number of resources created, as <c>affectedCount</c>.
    /// </summary>
    [ReadOnly]
    public IDictionary<string, object?>? Meta { get; init; }

    /// <summary>
    /// The local identifier (<c>lid</c>) to echo on each created resource, in request order, or null where
    /// its item carried none.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string?>? LocalIds { get; init; }

    /// <summary>
    /// Answers a bulk create with the resources it made.
    /// </summary>
    /// <param name="request">The request whose local identifiers are echoed.</param>
    /// <param name="created">The created resources, in request order, one for each item asked for.</param>
    /// <exception cref="ArgumentException">There is not one created resource for each item asked for.</exception>
    public static BulkCreatedDocument<T> For(BulkCreate<T> request, IReadOnlyList<T> created)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(created);

        if (created.Count != request.Data.Count)
        {
            throw new ArgumentException(
                $"{request.Data.Count} resources were asked for and {created.Count} were made. "
                + "An all-or-nothing create answers with one for each, in request order.",
                nameof(created));
        }

        return new BulkCreatedDocument<T>
        {
            Data = created,
            Meta = new Dictionary<string, object?> { ["affectedCount"] = created.Count },
            LocalIds = request.LocalIds,
        };
    }
}
