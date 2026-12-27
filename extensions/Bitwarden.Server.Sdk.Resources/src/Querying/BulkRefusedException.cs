using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// An all-or-nothing bulk operation refused, with every reason rather than the first.
/// </summary>
/// <param name="errors">Every failure, in request order.</param>
public sealed class BulkRefusedException(IReadOnlyList<Error> errors)
    : Exception("The request was refused; nothing was changed."), IProvideErrors
{
    /// <inheritdoc />
    public IReadOnlyList<Error> Errors { get; } = errors;
}
