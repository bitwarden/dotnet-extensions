using System.Text.Json;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// A request document broke the resource contract in a way that names a specific field.
/// </summary>
/// <remarks>
/// Carries the pointer because the serializer does not track the path inside a converter that
/// parses the document itself: a plain <see cref="JsonException"/> from one arrives in model state
/// keyed to the document root.
/// </remarks>
/// <param name="message">What was wrong, in prose.</param>
/// <param name="pointer">A JSON Pointer to the offending field.</param>
internal sealed class ResourceContractException(string message, string pointer)
    : JsonException(message, PathOf(pointer), null, null)
{
    /// <summary>
    /// A JSON Pointer to the offending field.
    /// </summary>
    public string Pointer { get; } = pointer;

    /// <summary>
    /// The pointer as a JSON path: <c>/data/1/lid</c> as <c>$.data[1].lid</c>.
    /// </summary>
    /// <remarks>
    /// Set as the exception's path because a body the default input formatter reads reaches model
    /// state as a message keyed by that path, without the exception.
    /// </remarks>
    private static string PathOf(string pointer) =>
        "$" + string.Concat(pointer
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => int.TryParse(segment, out _) ? $"[{segment}]" : $".{segment}"));
}
