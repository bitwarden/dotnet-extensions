using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// A service refused a request with more than one error. <see cref="InvalidRequestException"/> carries one.
/// </summary>
/// <param name="errors">The errors, in the order the service gave them.</param>
public sealed class RequestRefusedException(IReadOnlyList<Error> errors)
    : Exception("A service refused the request with more than one error."),
        IProvideErrors
{
    /// <inheritdoc />
    public IReadOnlyList<Error> Errors { get; } = errors;
}
