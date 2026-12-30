using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// What the token endpoint answers with when it refuses.
/// </summary>
/// <param name="Error">The OAuth error code.</param>
internal sealed record TokenRefusal(
    [property: JsonPropertyName("error")] string? Error);
