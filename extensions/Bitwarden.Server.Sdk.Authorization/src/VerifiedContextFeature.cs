namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// The default <see cref="IVerifiedContextFeature"/>: holds a call's verified context for the rest of the request.
/// </summary>
public sealed class VerifiedContextFeature : IVerifiedContextFeature
{
    /// <inheritdoc />
    public VerifiedContext? Context { get; set; }
}
