using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// A refusal that is passed on to the caller's own caller with the status and errors the service gave.
/// </summary>
/// <param name="statusCode">The status the service answered with.</param>
/// <param name="errors">The errors, in the order the service gave them.</param>
public sealed class RelayedRefusalException(int statusCode, IReadOnlyList<Error> errors)
    : Exception("A service refused the request."),
        IProvideErrors
{
    /// <inheritdoc />
    public int StatusCode { get; } = statusCode;

    /// <inheritdoc />
    public IReadOnlyList<Error> Errors { get; } = errors;
}
