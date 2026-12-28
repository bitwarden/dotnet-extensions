namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// The body of a request to an <see cref="AcceptsInvalidRequestsAttribute"/> handler that could not be read,
/// found in the request's features.
/// </summary>
/// <param name="Body">The bytes the client sent.</param>
public sealed record UnreadableRequestBody(ReadOnlyMemory<byte> Body);
