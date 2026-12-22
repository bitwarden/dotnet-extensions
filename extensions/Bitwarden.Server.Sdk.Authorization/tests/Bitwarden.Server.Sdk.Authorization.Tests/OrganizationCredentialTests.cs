using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// An organization credential is an organization's API key (client <c>organization.{id}</c>, the same organization as
/// its <c>client_sub</c>, no person, as the server's Identity issues it) or a machine's token naming an organization,
/// recognised only where the operation being called accepts one.
/// </summary>
public sealed class OrganizationCredentialTests
{
    private static readonly Guid Organization = new("0c000000-0000-4000-8000-00000000000c");
    private static readonly Guid Person = new("a1000000-0000-4000-8000-00000000000a");

    private static ClaimsPrincipal Token(
        string? organization,
        string? subject = null,
        bool authenticated = true,
        string? client = "",
        string? type = null,
        string authenticationType = "Bearer")
    {
        var claims = new List<Claim>();

        // A machine's token names its organization in its organization claim; an organization's API key, as the server's
        // Identity issues it, as its client's subject, with its client's type.
        if (organization is not null && type is "ServiceAccount" or "AccessConnector")
        {
            claims.Add(new Claim(CallerRole.OrganizationClaim, organization));
        }
        else if (organization is not null)
        {
            claims.Add(new Claim(TokenClients.ClientSubjectClaim, organization));
            claims.Add(new Claim("client_type", "Organization"));
        }

        // An organization's API key names it as its client unless a case says otherwise.
        if ((client == "" ? $"organization.{organization}" : client) is { } clientId)
        {
            claims.Add(new Claim(InternalCaller.ClientClaim, clientId));
        }

        if (type is not null)
        {
            claims.Add(new Claim(FlagSubject.TypeClaim, type));
        }

        if (subject is not null)
        {
            claims.Add(new Claim(CurrentContext.SubjectClaim, subject));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticated ? authenticationType : null));
    }

    private static DefaultHttpContext Request(ClaimsPrincipal caller, bool accepted)
    {
        var http = new DefaultHttpContext { User = caller };
        object[] metadata = accepted ? [new AcceptsOrganizationCredentialAttribute("widgets.read")] : [];
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(metadata), "GetWidget"));
        return http;
    }

    [Fact]
    public void Of_AnOrganizationAndNoPerson_IsTheOrganization()
    {
        Assert.Equal(Organization, OrganizationCredential.Of(Token(Organization.ToString())));
    }

    [Theory]
    [InlineData("a1000000-0000-4000-8000-00000000000a")]
    [InlineData("not-a-person")]
    [InlineData("")]
    public void Of_ASubjectBesideTheOrganization_Null(string subject)
    {
        Assert.Null(OrganizationCredential.Of(Token(Organization.ToString(), subject)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-an-identifier")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Of_NoOrganization_Null(string? organization)
    {
        Assert.Null(OrganizationCredential.Of(Token(organization)));
    }

    [Theory]
    [InlineData("ServiceAccount", "b2000000-0000-4000-8000-00000000000b")]
    [InlineData("AccessConnector", "access-connector.c3000000-0000-4000-8000-00000000000c")]
    public void Of_AMachinesTokenNamingAnOrganization_IsTheOrganization(string type, string client)
    {
        Assert.Equal(Organization, OrganizationCredential.Of(Token(Organization.ToString(), client: client, type: type)));
    }

    [Theory]
    [InlineData("ServiceAccount", "b2000000-0000-4000-8000-00000000000b")]
    [InlineData("AccessConnector", "access-connector.c3000000-0000-4000-8000-00000000000c")]
    public void KeyOf_AMachinesTokenNamingAnOrganization_Null(string type, string client)
    {
        Assert.Null(OrganizationCredential.KeyOf(Token(Organization.ToString(), client: client, type: type)));
    }

    [Fact]
    public void KeyOf_AnOrganizationsKey_IsTheOrganization()
    {
        Assert.Equal(Organization, OrganizationCredential.KeyOf(Token(Organization.ToString())));
    }

    [Fact]
    public void Of_AnUntypedTokenNamingAnOrganizationWithoutItsClient_Null()
    {
        Assert.Null(OrganizationCredential.Of(Token(Organization.ToString(), client: "b2000000-0000-4000-8000-00000000000b")));
    }

    [Fact]
    public void Of_NoClient_Null()
    {
        Assert.Null(OrganizationCredential.Of(Token(Organization.ToString(), client: null)));
    }

    [Fact]
    public void Of_AnotherOrganizationsClient_Null()
    {
        Assert.Null(OrganizationCredential.Of(Token(Organization.ToString(), client: $"organization.{Person}")));
    }

    [Fact]
    public void Of_TypedOrganization_IsTheOrganization()
    {
        Assert.Equal(Organization, OrganizationCredential.Of(Token(Organization.ToString(), type: "Organization")));
    }

    [Fact]
    public void DeclaredBy_AnOperationAcceptingOne_IsItsDeclaration()
    {
        var declared = OrganizationCredential.DeclaredBy(Request(Token(null), accepted: true));

        Assert.Equal("widgets.read", Assert.IsType<AcceptsOrganizationCredentialAttribute>(declared).Scope);
    }

    [Fact]
    public void DeclaredBy_AnOperationAcceptingNone_Null()
    {
        Assert.Null(OrganizationCredential.DeclaredBy(Request(Token(null), accepted: false)));
        Assert.Null(OrganizationCredential.DeclaredBy(new DefaultHttpContext()));
    }

    [Fact]
    public void Accepted_ACredentialWhereAccepted_IsItsOrganization()
    {
        Assert.Equal(Organization, OrganizationCredential.Accepted(Request(Token(Organization.ToString()), accepted: true)));
    }

    [Fact]
    public void Accepted_ACredentialWhereNotAccepted_Null()
    {
        Assert.Null(OrganizationCredential.Accepted(Request(Token(Organization.ToString()), accepted: false)));
    }

    [Fact]
    public void Accepted_Unauthenticated_Null()
    {
        Assert.Null(OrganizationCredential.Accepted(Request(Token(Organization.ToString(), authenticated: false), accepted: true)));
    }

    [Fact]
    public void Accepted_AnIdentityOfAnotherAuthenticationType_Null()
    {
        Assert.Null(OrganizationCredential.Accepted(
            Request(Token(Organization.ToString(), authenticationType: "Cookies"), accepted: true)));
    }

    [Fact]
    public void Accepted_APersonsSession_Null()
    {
        Assert.Null(OrganizationCredential.Accepted(Request(Token(Organization.ToString(), Person.ToString()), accepted: true)));
    }
}
