using Bitwarden.Server.Sdk.Context;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// A call's context, as the context token Identity signed for it says.
/// </summary>
/// <param name="Organization">The organization the call concerns.</param>
/// <param name="User">The user it is made on behalf of.</param>
/// <param name="Provider">The provider on whose authority it is made.</param>
/// <param name="Context">The <see cref="BitwardenHeaders.Context"/> object.</param>
/// <param name="Token">The context token itself, the subject of this service's own onward calls.</param>
/// <param name="Mode"><see cref="ContextToken.Delegated"/> or <see cref="ContextToken.Asserted"/>.</param>
/// <param name="Hops">
/// How many services the call passed through, its <c>act</c> chain's length: 1 for a call straight from the service that
/// asserted or first delegated the context.
/// </param>
public sealed record VerifiedContext(
    Guid? Organization,
    Guid? User,
    Guid? Provider,
    ContextValue Context,
    string Token,
    string Mode,
    int Hops = 1)
{
    /// <summary>
    /// <see cref="ContextToken.Delegated"/> or <see cref="ContextToken.Asserted"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The mode is neither.</exception>
    public string Mode
    {
        get;
        init => field = ValidMode(value);
    } = ValidMode(Mode);

    /// <summary>
    /// How many services the call passed through, its <c>act</c> chain's length: 1 for a call straight from the service
    /// that asserted or first delegated the context.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The count is less than 1.</exception>
    public int Hops
    {
        get;
        init => field = ValidHops(value);
    } = ValidHops(Hops);

    /// <summary>
    /// What the record holds, without the context token, so a log or an exception never carries it.
    /// </summary>
    public override string ToString() =>
        $"{nameof(VerifiedContext)} {{ {nameof(Organization)} = {Organization}, {nameof(User)} = {User}, "
        + $"{nameof(Provider)} = {Provider}, {nameof(Context)} = {Context}, {nameof(Mode)} = {Mode}, {nameof(Hops)} = {Hops} }}";

    private static string ValidMode(string mode) =>
        mode is ContextToken.Delegated or ContextToken.Asserted
            ? mode
            : throw new ArgumentOutOfRangeException(
                nameof(Mode), mode, $"A verified context's mode is {ContextToken.Delegated} or {ContextToken.Asserted}.");

    private static int ValidHops(int hops) =>
        hops >= 1
            ? hops
            : throw new ArgumentOutOfRangeException(
                nameof(Hops), hops, "A verified context passed through at least one service, so its hops are 1 or more.");
}
