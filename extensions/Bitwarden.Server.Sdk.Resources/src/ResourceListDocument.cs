using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// A collection of resources, returned whole.
/// </summary>
/// <typeparam name="T">The resource.</typeparam>
public sealed record ResourceListDocument<T> : ISparseDocument where T : Resource
{
    /// <summary>
    /// The resources.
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
    [ReadOnly]
    public IDictionary<string, object?>? Meta { get; init; }
}
