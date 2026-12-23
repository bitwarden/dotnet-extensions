using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// What a bulk action is given: one body for every resource, or one body each.
/// </summary>
/// <typeparam name="TInput">What the single-resource action accepts as its body.</typeparam>
/// <remarks>
/// On the wire, <c>data</c> holds an object to give every resource the same body, or an array to
/// give each its own.
/// </remarks>
[JsonConverter(typeof(BulkInputJsonConverterFactory))]
public sealed class BulkInput<TInput>
{
    /// <summary>
    /// The body every targeted resource is given, when there is one.
    /// </summary>
    public TInput? Every { get; init; }

    /// <summary>
    /// The body each targeted resource is given, in the order they were named.
    /// </summary>
    public IReadOnlyList<TInput>? Each { get; init; }

    /// <summary>
    /// Whether a body was given per resource rather than one for all of them.
    /// </summary>
    public bool IsPerResource => Each is not null;

    /// <summary>
    /// The body for the resource at a position.
    /// </summary>
    /// <param name="index">Which of the named resources, from zero.</param>
    public TInput? At(int index) => Each is null ? Every : Each[index];
}
