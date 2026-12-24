using System.Text.Json;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A change applied to every targeted resource.
/// </summary>
/// <typeparam name="T">The resource being changed.</typeparam>
/// <remarks>
/// <para>
/// Not a resource document: it carries the fields being changed, and the <c>ids</c> or
/// <c>filter</c> selecting what to change them on.
/// </para>
/// <para>
/// A request naming neither <c>ids</c> nor a <c>filter</c> is refused.
/// </para>
/// </remarks>
public sealed record BulkUpdate<T> : BulkTargeting<T> where T : Resource
{
    /// <summary>
    /// The fields being changed, by their published names.
    /// </summary>
    /// <remarks>
    /// A partial by construction: a field absent from it is a field left alone, which is what
    /// distinguishes this from the replace semantics of a <c>PUT</c>.
    /// </remarks>
    public required IReadOnlyDictionary<string, JsonElement> Update { get; init; }
}
