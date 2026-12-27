using System.Text.Json;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A change applied to every targeted resource.
/// </summary>
/// <typeparam name="T">The resource being changed.</typeparam>
/// <remarks>
/// A request naming neither <c>ids</c> nor a <c>filter</c> is refused.
/// </remarks>
public sealed record BulkUpdate<T> : BulkTargeting<T> where T : Resource
{
    /// <summary>
    /// The fields being changed, by their published names.
    /// </summary>
    /// <remarks>
    /// A field left out is left alone.
    /// </remarks>
    public required IReadOnlyDictionary<string, JsonElement> Update { get; init; }
}
