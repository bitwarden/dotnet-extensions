using System.Security.Claims;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

public sealed class TokenClientsTests
{
    private static readonly Guid Person = new("a1000000-0000-4000-8000-00000000000a");
    private static readonly Guid Organization = new("0c000000-0000-4000-8000-00000000000c");

    private static ClaimsPrincipal Token(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), "Bearer"));

    [Fact]
    public void KindOf_ASubThatIsAnIdentifier_Person()
    {
        Assert.Equal(TokenClientKind.Person, TokenClients.KindOf(Token(("sub", Person.ToString()))));
    }

    [Fact]
    public void KindOf_TypedUserWithASub_Person()
    {
        Assert.Equal(TokenClientKind.Person, TokenClients.KindOf(Token(("type", "User"), ("sub", Person.ToString()))));
    }

    [Theory]
    [InlineData("not-a-person")]
    [InlineData("send:5e4d0000-0000-4000-8000-000000000001")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("")]
    public void KindOf_ASubThatIsNoIdentifier_None(string subject)
    {
        Assert.Equal(TokenClientKind.None, TokenClients.KindOf(Token(("sub", subject))));
    }

    [Theory]
    [InlineData("ServiceAccount", "ServiceAccount")]
    [InlineData("AccessConnector", "AccessConnector")]
    [InlineData("Send", "Send")]
    public void KindOf_TypedAMachineOrSend_ThatKindWhateverItsSub(string type, string expected)
    {
        Assert.Equal(expected, TokenClients.KindOf(Token(("type", type), ("sub", Person.ToString()))).ToString());
    }

    [Fact]
    public void KindOf_ATypeItDoesNotKnow_None()
    {
        Assert.Equal(TokenClientKind.None, TokenClients.KindOf(Token(("type", "Installation"), ("sub", Person.ToString()))));
    }

    [Fact]
    public void KindOf_TypedOrganizationWithASub_None()
    {
        Assert.Equal(TokenClientKind.None, TokenClients.KindOf(Token(("type", "Organization"), ("sub", Person.ToString()))));
    }

    [Fact]
    public void KindOf_AnOrganizationsKeyAsTheServerIssuesIt_Organization()
    {
        Assert.Equal(TokenClientKind.Organization, TokenClients.KindOf(ServerIssuedOrganizationKey()));
    }

    [Fact]
    public void KindOf_NoClaims_None()
    {
        Assert.Equal(TokenClientKind.None, TokenClients.KindOf(Token()));
    }

    [Fact]
    public void PersonOf_APersonsToken_ThePerson()
    {
        Assert.Equal(Person, TokenClients.PersonOf(Token(("sub", Person.ToString()))));
    }

    [Fact]
    public void PersonOf_AMachinesTokenWithAnIdentifierSub_Null()
    {
        Assert.Null(TokenClients.PersonOf(Token(("type", "ServiceAccount"), ("sub", Person.ToString()))));
    }

    private static ClaimsPrincipal ServerIssuedOrganizationKey(string? clientId = null, string? clientSubject = null) =>
        Token(
            ("client_id", clientId ?? $"organization.{Organization}"),
            ("client_sub", clientSubject ?? Organization.ToString()),
            ("client_type", "Organization"),
            ("scope", "api.organization"));

    [Fact]
    public void OrganizationOf_AKeyAsTheServerIssuesIt_TheOrganization()
    {
        Assert.Equal(Organization, TokenClients.OrganizationOf(ServerIssuedOrganizationKey()));
    }

    [Fact]
    public void OrganizationOf_ASubBesideIt_Null()
    {
        Assert.Null(TokenClients.OrganizationOf(Token(
            ("client_id", $"organization.{Organization}"), ("client_sub", Organization.ToString()), ("sub", Person.ToString()))));
    }

    [Fact]
    public void OrganizationOf_AnotherClient_Null()
    {
        Assert.Null(TokenClients.OrganizationOf(ServerIssuedOrganizationKey(clientId: "web")));
    }

    [Fact]
    public void OrganizationOf_ClientNamingAnotherOrganization_Null()
    {
        Assert.Null(TokenClients.OrganizationOf(ServerIssuedOrganizationKey(clientId: $"organization.{Guid.NewGuid()}")));
    }

    [Fact]
    public void OrganizationOf_AllZeroOrganization_Null()
    {
        Assert.Null(TokenClients.OrganizationOf(
            ServerIssuedOrganizationKey(clientId: $"organization.{Guid.Empty}", clientSubject: Guid.Empty.ToString())));
    }

    [Fact]
    public void OrganizationOf_NoClientSubject_Null()
    {
        Assert.Null(TokenClients.OrganizationOf(Token(("client_id", $"organization.{Organization}"))));
    }

    // The organization is the client's subject; an organization claim beside the client names nothing here.
    [Fact]
    public void OrganizationOf_AnOrganizationClaimInsteadOfAClientSubject_Null()
    {
        Assert.Null(TokenClients.OrganizationOf(Token(
            ("client_id", $"organization.{Organization}"), ("organization", Organization.ToString()))));
    }

    [Fact]
    public void IssuedFor_AKeyAsTheServerIssuesIt_ItsOrganization()
    {
        Assert.Equal(Organization, TokenClients.IssuedFor(ServerIssuedOrganizationKey()));
    }

    [Fact]
    public void IssuedFor_APersonsSessionForAnOrganization_ItsOrganizationClaim()
    {
        Assert.Equal(Organization, TokenClients.IssuedFor(Token(("sub", Person.ToString()), ("organization", Organization.ToString()))));
    }

    [Fact]
    public void IssuedFor_APersonsSessionNamingNone_Null()
    {
        Assert.Null(TokenClients.IssuedFor(Token(("sub", Person.ToString()))));
    }

    [Theory]
    [InlineData("a1000000-0000-4000-8000-00000000000a", true)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    [InlineData("not-an-identifier", false)]
    [InlineData(null, false)]
    public void Identifier_OnlyANonZeroIdentifier(string? value, bool expected)
    {
        Assert.Equal(expected, TokenClients.Identifier(value) is not null);
    }
}
