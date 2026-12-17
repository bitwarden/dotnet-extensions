using System.Security.Claims;
using Bitwarden.Server.Sdk.Context;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// The party a token's feature flags are evaluated for, by the kind of client it was issued to, and when two such
/// parties are the same one.
/// </summary>
public sealed class FlagSubjectTests
{
    private static readonly Guid Person = new("a1000000-0000-4000-8000-00000000000a");
    private static readonly Guid OrganizationA = new("a0000000-0000-4000-8000-0000000000aa");
    private static readonly Guid OrganizationB = new("b0000000-0000-4000-8000-0000000000bb");
    private static readonly Guid Machine = new("c0000000-0000-4000-8000-0000000000cc");
    private static readonly Guid Connector = new("d0000000-0000-4000-8000-0000000000dd");

    private static ClaimsPrincipal Token(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "Bearer"));

    /// <summary>
    /// An organization's API key, as the server's Identity issues it: the client's own claims prefixed <c>client_</c>,
    /// its organization in <c>client_sub</c>, and no <c>sub</c>.
    /// </summary>
    private static (string Type, string Value)[] OrganizationKey(Guid organization) =>
        [("client_id", $"organization.{organization}"), ("client_sub", organization.ToString()), ("client_type", "Organization")];

    [Fact]
    public void Of_APersonsToken_IsThePersonWithTheOrganizationsItLists()
    {
        var subject = FlagSubject.Of(Token(
            ("sub", Person.ToString()),
            ("organizations", OrganizationA.ToString()),
            ("organizations", OrganizationB.ToString()),
            ("organizations", OrganizationA.ToString()),
            ("organizations", "not-an-identifier")));

        Assert.Equal(FlagSubjectKind.User, subject.Kind);
        Assert.Equal(Person, subject.Key);
        Assert.Equal([OrganizationA, OrganizationB], subject.Organizations);
    }

    [Fact]
    public void Of_ATokenNamingNobody_IsAnonymous()
    {
        Assert.Equal(FlagSubject.Anonymous, FlagSubject.Of(Token()));
    }

    // An organization's API key, as the server's Identity issues it, carries its type as client_type, not type, so the
    // server's feature flag context takes it for a User's: nobody in particular, listing no organizations and in the
    // one it is.
    [Fact]
    public void Of_AnOrganizationsClientListingNone_IsInThatOrganization()
    {
        var subject = FlagSubject.Of(Token(OrganizationKey(OrganizationA)));

        Assert.Equal(new FlagSubject(FlagSubjectKind.User, null, [OrganizationA]), subject);
    }

    // Only an organization's client: another client's organization claim lists nothing.
    [Fact]
    public void Of_AnotherClientsOrganizationClaim_ListsNothing()
    {
        var subject = FlagSubject.Of(Token(("client_id", "web"), ("organization", OrganizationA.ToString())));

        Assert.Equal(FlagSubject.Anonymous, subject);
    }

    // A token typed Organization is the server's IdentityClientType.Organization, keyed as the server keys it: by the
    // organization whose API key the token is.
    [Fact]
    public void Of_AnOrganizationsKeyTypedOrganization_IsTheOrganization()
    {
        var subject = FlagSubject.Of(Token([.. OrganizationKey(OrganizationA), ("type", "Organization")]));

        Assert.Equal(new FlagSubject(FlagSubjectKind.Organization, OrganizationA, null), subject);
    }

    // The organization claim names a person's or a machine's organization, never the organization a token is: a token
    // typed Organization that is no organization's key has no key.
    [Fact]
    public void Of_ATokenTypedOrganizationThatIsNoOrganizationsKey_HasNoKey()
    {
        var subject = FlagSubject.Of(Token(("type", "Organization"), ("organization", OrganizationA.ToString())));

        Assert.Equal(new FlagSubject(FlagSubjectKind.Organization, null, null), subject);
    }

    [Fact]
    public void Of_AMachineAccountsToken_IsTheMachineAccount()
    {
        var subject = FlagSubject.Of(Token(
            ("type", "ServiceAccount"), ("service_account", Machine.ToString()), ("organization", OrganizationA.ToString())));

        Assert.Equal(new FlagSubject(FlagSubjectKind.ServiceAccount, Machine, null), subject);
    }

    // The server's Identity names the machine account in sub.
    [Fact]
    public void Of_AMachineAccountsTokenNamingItInSub_IsTheMachineAccount()
    {
        var subject = FlagSubject.Of(Token(
            ("sub", Machine.ToString()), ("type", "ServiceAccount"), ("organization", OrganizationA.ToString())));

        Assert.Equal(new FlagSubject(FlagSubjectKind.ServiceAccount, Machine, null), subject);
    }

    [Fact]
    public void Of_AMachineAccountsTokenNamingTwoAccounts_IsTheOneInSub()
    {
        var subject = FlagSubject.Of(Token(
            ("sub", Machine.ToString()),
            ("type", "ServiceAccount"),
            ("service_account", Connector.ToString()),
            ("organization", OrganizationA.ToString())));

        Assert.Equal(new FlagSubject(FlagSubjectKind.ServiceAccount, Machine, null), subject);
    }

    [Fact]
    public void Of_AMachineAccountsTokenNamingNoAccount_IsItsOrganization()
    {
        var subject = FlagSubject.Of(Token(("type", "ServiceAccount"), ("organization", OrganizationA.ToString())));

        Assert.Equal(new FlagSubject(FlagSubjectKind.ServiceAccount, OrganizationA, null), subject);
    }

    [Fact]
    public void Of_AnAccessConnectorsToken_IsTheConnectorWithItsOrganization()
    {
        var subject = FlagSubject.Of(Token(
            ("type", "AccessConnector"), ("access_connector", Connector.ToString()), ("organization", OrganizationA.ToString())));

        Assert.Equal(new FlagSubject(FlagSubjectKind.AccessConnector, Connector, [OrganizationA]), subject);
    }

    // The server's Identity names the access connector in sub.
    [Fact]
    public void Of_AnAccessConnectorsTokenNamingItInSub_IsTheConnectorWithItsOrganization()
    {
        var subject = FlagSubject.Of(Token(
            ("sub", Connector.ToString()), ("type", "AccessConnector"), ("organization", OrganizationA.ToString())));

        Assert.Equal(new FlagSubject(FlagSubjectKind.AccessConnector, Connector, [OrganizationA]), subject);
    }

    [Fact]
    public void Of_AnAccessConnectorsTokenNamingTwoConnectors_IsTheOneInSub()
    {
        var subject = FlagSubject.Of(Token(
            ("sub", Connector.ToString()),
            ("type", "AccessConnector"),
            ("access_connector", Machine.ToString()),
            ("organization", OrganizationA.ToString())));

        Assert.Equal(new FlagSubject(FlagSubjectKind.AccessConnector, Connector, [OrganizationA]), subject);
    }

    [Fact]
    public void Of_ASendsToken_IsAnonymous()
    {
        var subject = FlagSubject.Of(Token(("type", "Send"), ("sub", Person.ToString())));

        Assert.Equal(FlagSubject.Anonymous, subject);
    }

    [Fact]
    public void Equals_TheSameOrganizationsInAnotherOrder_IsTheSameSubject()
    {
        var first = new FlagSubject(FlagSubjectKind.User, Person, [OrganizationA, OrganizationB]);
        var second = new FlagSubject(FlagSubjectKind.User, Person, [OrganizationB, OrganizationA]);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void Equals_NoOrganizationsAndAnEmptyList_IsTheSameSubject()
    {
        Assert.Equal(new FlagSubject(FlagSubjectKind.User, Person, null), new FlagSubject(FlagSubjectKind.User, Person, []));
    }

    [Fact]
    public void Equals_AnotherKindKeyOrOrganization_IsAnotherSubject()
    {
        var subject = new FlagSubject(FlagSubjectKind.User, Person, [OrganizationA]);

        Assert.NotEqual(subject, new FlagSubject(FlagSubjectKind.Organization, Person, [OrganizationA]));
        Assert.NotEqual(subject, new FlagSubject(FlagSubjectKind.User, Machine, [OrganizationA]));
        Assert.NotEqual(subject, new FlagSubject(FlagSubjectKind.User, Person, [OrganizationB]));
    }
}
