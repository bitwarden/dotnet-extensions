using System.Security.Claims;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// What proves whom a request is for, for a service's own calls to exchange their context token from: the session a
/// product service validated, when it names a party, or the context token a domain service's call carried.
/// </summary>
public sealed class CallerProofTests
{
    private const string Session = "a-session-token";

    private static readonly Guid Organization = new("0c000000-0000-4000-8000-00000000000c");

    /// <summary>
    /// A validated token's claims, by the kind of client it was issued to.
    /// </summary>
    private static Claim[] Token(string kind) => kind switch
    {
        "person" => [new("sub", Guid.NewGuid().ToString())],
        "organization" => [new("client_id", $"organization.{Organization}"), new("client_sub", Organization.ToString()), new("client_type", "Organization")],
        "machine" => [new("type", "ServiceAccount"), new("organization", Organization.ToString())],
        "connector" => [new("type", "AccessConnector"), new("organization", Organization.ToString())],
        "send" => [new("type", "Send"), new("sub", "send:a-send"), new("send_id", "a-send")],
        "service" => [new(InternalCaller.ClientClaim, "internal.gadget-service")],
        _ => [new("sub", "not-a-person")],
    };

    private static DefaultHttpContext Request(
        string? authorization = $"Bearer {Session}", bool authenticated = true, string kind = "person")
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(Token(kind), authenticated ? "Bearer" : null)),
        };

        if (authorization is not null)
        {
            http.Request.Headers.Authorization = authorization;
        }

        return http;
    }

    private static CallerProof Proof(HttpContext? http, bool productService) => new(new Accessor(http), productService);

    [Theory]
    [InlineData("person")]
    [InlineData("organization")]
    [InlineData("machine")]
    [InlineData("connector")]
    public void ProductService_ATokenNamingAParty_IsTheBearerToken(string kind)
    {
        Assert.Equal(Session, Proof(Request(kind: kind), productService: true).SubjectToken);
    }

    // The scheme is matched without regard to case, as HTTP's are, and the token read without surrounding space.
    [Fact]
    public void ProductService_ALowerCaseSchemeAndSpacing_IsTheBearerToken()
    {
        Assert.Equal(Session, Proof(Request($"bearer  {Session} "), productService: true).SubjectToken);
    }

    // A Send's token names no party, whatever its sub, so it proves nobody; nor does a token of no kind.
    [Theory]
    [InlineData("send")]
    [InlineData("nobody")]
    public void ProductService_ATokenNamingNoParty_IsNone(string kind)
    {
        Assert.Null(Proof(Request(kind: kind), productService: true).SubjectToken);
    }

    [Fact]
    public void ProductService_Unauthenticated_IsNone()
    {
        Assert.Null(Proof(Request(authenticated: false), productService: true).SubjectToken);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Bearer")]
    public void ProductService_NoBearerToken_IsNone(string? authorization)
    {
        Assert.Null(Proof(Request(authorization), productService: true).SubjectToken);
    }

    // A product service never forwards a context token a call carried: the session is its only proof.
    [Fact]
    public void ProductService_AKeptContextToken_IsNotItsProof()
    {
        var http = Request(authorization: null);
        ContextHeaders.Keep(http, Verified("a-context-token"));

        Assert.Null(Proof(http, productService: true).SubjectToken);
    }

    [Fact]
    public void DomainService_AVerifiedContextToken_IsThatToken()
    {
        var http = Request(kind: "service");
        ContextHeaders.Keep(http, Verified("a-context-token"));

        Assert.Equal("a-context-token", Proof(http, productService: false).SubjectToken);
    }

    // Only another service's call carries a context token a domain service believes, as IContext reads it.
    [Theory]
    [InlineData("person", true)]
    [InlineData("send", true)]
    [InlineData("service", false)]
    public void DomainService_AKeptContextTokenFromAnybodyButAService_IsNone(string kind, bool authenticated)
    {
        var http = Request(authenticated: authenticated, kind: kind);
        ContextHeaders.Keep(http, Verified("a-context-token"));

        Assert.Null(Proof(http, productService: false).SubjectToken);
    }

    // Its caller's own bearer token is a service's credential, not proof of whom the call is for.
    [Fact]
    public void DomainService_NoVerifiedContextToken_IsNone()
    {
        Assert.Null(Proof(Request(), productService: false).SubjectToken);
    }

    // Outside a request (a message consumer, a job), nothing proves whom a call is for.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OutsideARequest_IsNone(bool productService)
    {
        var proof = new CallerProof(new HttpContextAccessor(), productService);

        Assert.Null(proof.SubjectToken);
    }

    private static VerifiedContext Verified(string token) =>
        new(null, Guid.NewGuid(), null, new ContextValue(), token, ContextToken.Delegated);

    /// <summary>
    /// The request being handled, held plainly rather than flowed with the async context.
    /// </summary>
    private sealed class Accessor(HttpContext? http) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = http;
    }
}
