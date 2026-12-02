namespace Bitwarden.Server.Sdk.Context;

/// <summary>
/// What <see cref="BitwardenHeaders.Context"/> carries: version 1 of a closed object.
/// </summary>
/// <remarks>
/// <para>
/// A member belongs here only if the callee can't derive it, it says who acted or where the request
/// came from, and more than one operation reads it.
/// </para>
/// <para>
/// A host believes the value only as <see cref="BitwardenHeaders.Delegation"/> signs it, and refuses
/// a plain header that disagrees.
/// </para>
/// </remarks>
public sealed record ContextValue
{
    /// <summary>
    /// The address the originating request came from, as the receiving service saw it through the
    /// proxies it trusts. Read for audit records, security mail and IP allowlists.
    /// </summary>
    /// <remarks>
    /// IPv4 as four decimal numbers, or IPv6 without a zone. <see cref="ContextHeader"/> writes and reads it in
    /// canonical form.
    /// </remarks>
    public string? ClientIp { get; init; }

    /// <summary>
    /// The kind of client the originating request was made from. Read for audit records and security
    /// mail.
    /// </summary>
    public string? DeviceType { get; init; }

    /// <summary>
    /// The client's own identifier for its device. Read to spare that device a push notification about
    /// what it did itself.
    /// </summary>
    public string? DeviceIdentifier { get; init; }

    /// <summary>
    /// The kind of credential the originating request presented. Audit-only.
    /// </summary>
    public CallerCredential? Credential { get; init; }

    /// <summary>
    /// On a <see cref="CallerCredential.System"/> call, the person the audit record names as having
    /// acted. Audit-only.
    /// </summary>
    public Guid? RecordedUser { get; init; }

    /// <summary>
    /// The provider whose staff member is acting in one of its client organizations. Audit-only.
    /// </summary>
    public Guid? RecordedProvider { get; init; }

    /// <summary>
    /// The organizations of the party feature flags are evaluated for: those a person is a confirmed
    /// member of, or the one a credential that isn't a person's acts for. For feature flag targeting
    /// only. Never an authority, a row filter or an audit fact. At most
    /// <see cref="ContextHeader.MaximumOrganizations"/>.
    /// </summary>
    public IReadOnlyList<Guid>? Organizations { get; init; }

    /// <summary>
    /// The kind of party feature flags are evaluated for. For feature flag targeting only. Not written
    /// when it is <see cref="FlagSubjectKind.User"/>, the default.
    /// </summary>
    public FlagSubjectKind FlagKind { get; init; }

    /// <summary>
    /// The party feature flags are evaluated for, by identifier; none for nobody in particular. For
    /// feature flag targeting only.
    /// </summary>
    public Guid? FlagKey { get; init; }

    /// <summary>
    /// The version of the client the originating request was made from: two to four whole numbers
    /// with no leading zero, joined by dots, as <see cref="Version.ToString()"/> writes one. For feature flag targeting only.
    /// </summary>
    public string? ClientVersion { get; init; }

    /// <summary>
    /// Whether that client said it is a prerelease. Carried only when true, and only alongside
    /// <see cref="ClientVersion"/>. For feature flag targeting only.
    /// </summary>
    public bool ClientVersionIsPrerelease { get; init; }

    /// <summary>
    /// Whether there is nothing to carry.
    /// </summary>
    public bool IsEmpty =>
        ClientIp is null && DeviceType is null && DeviceIdentifier is null && Credential is null && RecordedUser is null
        && RecordedProvider is null && Organizations is not { Count: > 0 } && FlagKind == FlagSubjectKind.User
        && FlagKey is null && ClientVersion is null && !ClientVersionIsPrerelease;
}
