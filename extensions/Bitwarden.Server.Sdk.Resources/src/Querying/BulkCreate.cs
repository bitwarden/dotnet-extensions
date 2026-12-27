using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// The creation of many resources.
/// </summary>
/// <typeparam name="T">The resource being created.</typeparam>
public sealed record BulkCreate<T> where T : Resource
{
    /// <summary>
    /// The resources to create.
    /// </summary>
    public required IReadOnlyList<T> Data { get; init; }

    /// <summary>
    /// The local identifier (<c>lid</c>) each item in <see cref="Data"/> carried, in the same order, or null
    /// where it carried none.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string?> LocalIds { get; internal set; } = [];

    /// <inheritdoc cref="BulkTargeting{T}.Atomicity"/>
    [JsonIgnore]
    public Atomicity Atomicity { get; internal set; } = Atomicity.AllOrNothing;

    /// <summary>
    /// The local identifier the item at a position carried, or null.
    /// </summary>
    /// <param name="index">The item's position, from zero.</param>
    public string? LocalIdAt(int index) => index < LocalIds.Count ? LocalIds[index] : null;
}
