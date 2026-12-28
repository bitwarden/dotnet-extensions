using System.Text.Json;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Reads and validates a resource document from a request body.
/// </summary>
internal static class ResourceDocumentReading
{
    /// <summary>
    /// The key of the request item a failure is left under.
    /// </summary>
    internal const string FailureKey = "bitwarden.document-failure";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, JsonSerializerOptions), IReadOnlySet<string>> ReadOnly = new();

    /// <summary>
    /// The document, or the failure the request is refused with, left in the request's items too.
    /// </summary>
    public static async Task<(object? Document, DocumentFailure? Failure)> ReadAsync(
        Microsoft.AspNetCore.Http.HttpContext http,
        Type documentType,
        Type resourceType,
        JsonSerializerOptions options)
    {
        using var reader = new StreamReader(http.Request.Body);
        var body = await reader.ReadToEndAsync(http.RequestAborted);

        var failure = ResourceDocumentBinding.TryBind(
            body,
            options.GetTypeInfo(resourceType),
            ResourceTypes.For(resourceType),
            ReadOnlyDocumentMembers(documentType, options),
            out var document);

        if (failure is null)
        {
            try
            {
                return (document.Deserialize(documentType, options), null);
            }
            catch (JsonException unconvertible)
            {
                // Binding checks each value's JSON kind, not whether its type can hold it: "abc"
                // for a Guid, or a number too large for an int, gets this far.
                failure = ResourceDocumentBinding.Unconvertible(unconvertible.Path);
            }
        }

        http.Items[FailureKey] = failure;

        return (null, failure);
    }

    /// <summary>
    /// The document's own members a caller may not set, by wire name.
    /// </summary>
    /// <remarks>
    /// Read from the CLR type because a type with a converter reports no properties through System.Text.Json.
    /// </remarks>
    private static IReadOnlySet<string> ReadOnlyDocumentMembers(Type documentType, JsonSerializerOptions options) =>
        ReadOnly.GetOrAdd((documentType, options), key => key.Item1
            .GetProperties()
            .Where(property => property.IsDefined(typeof(ReadOnlyAttribute), inherit: true))
            .Select(property => key.Item2.PropertyNamingPolicy?.ConvertName(property.Name) ?? property.Name)
            .ToHashSet(StringComparer.Ordinal));
}
