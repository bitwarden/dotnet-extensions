using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// The wholesale replacement of many resources.
/// </summary>
/// <typeparam name="T">The resource being replaced.</typeparam>
/// <remarks>
/// A field left out is cleared, not kept.
/// </remarks>
public sealed record BulkReplace<T> where T : Resource
{
    /// <summary>
    /// The resources to replace, each carrying its identifier.
    /// </summary>
    public required IReadOnlyList<T> Data { get; init; }

    /// <inheritdoc cref="BulkTargeting{T}.Atomicity"/>
    [JsonIgnore]
    public Atomicity Atomicity { get; internal set; } = Atomicity.AllOrNothing;
}
