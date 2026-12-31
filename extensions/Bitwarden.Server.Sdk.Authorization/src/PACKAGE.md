# Bitwarden.Server.Sdk.Authorization

**Audience:** engineers writing a Bitwarden service who declare who may call its operations, and engineers composing a
service host without Bitwarden.Server.Sdk.Service.

## About

Who may call a Bitwarden service's operation, on whose behalf, and for which owner: it fills `IContext`, refuses a
context it can't believe, and checks each operation's `[Authorization]`. Bitwarden.Server.Sdk.Service registers and
orders it for every service; reference it directly to compose a host yourself, or to declare an operation's
requirements in a library. It depends on ASP.NET Core, Bitwarden.Server.Sdk.Authentication, Bitwarden.Server.Sdk.Context
and Bitwarden.Server.Sdk.Errors.

## Installing

```bash
dotnet add package Bitwarden.Server.Sdk.Authorization
```

## Configuration

| Setting                          | Default | What it does                                                                                                                                                         |
| -------------------------------- | ------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `ForwardedHeaders:KnownProxies`  | None    | Comma-separated addresses or host names of proxies whose `X-Forwarded-For` and `X-Forwarded-Proto` are believed.                                                     |
| `ForwardedHeaders:KnownNetworks` | None    | Comma-separated CIDR networks of such proxies.                                                                                                                       |
| `CallChain:RefuseReentry`        | `false` | When true, a call back into the service while its own request waits is refused (`500`) rather than logged and counted, unless the operation says `[AcceptsReentry]`. |

A trusted proxy chooses the address a request is recorded and rate-limited under: see "Trust the proxies in front of
the service" below. The bearer handler's settings, `Authentication:Schemes:Bearer:*`, are read by
Bitwarden.Server.Sdk.Authentication.

## Key concepts

- **Closed by default.** An operation that says nothing demands an authenticated caller. A refused caller gets `401` or
  `403` with the standard error document, naming the requirement not met.
- **Product or domain service.** A product service is called by people and fills `IContext` from their session. A
  domain service is called with the calling service's own token, never a person's, and believes a context only from
  the context token Identity signed for that one call. "Know what each kind of service believes" below has the detail.
- **Current standing.** A product service authorizes a person from what they hold now, never from the role their
  session was issued with: `ICurrentStanding` answers, once per request, before authorization. A session naming an
  organization or provider the person no longer holds is refused before any handler, and one whose standing wasn't
  read is refused at authorization rather than trusted from its claims.
- **Believed identities.** The package's own checks and `IContext` read identity, scopes and context only from the
  Bearer scheme's identity, which the package types `Bearer`, and identities whose authentication type the service
  names in `CallerAuthorizationOptions.TrustedAuthenticationTypes`. Another scheme's identity proves nothing to them.
- **Kinds of token.** A token is read as the server reads it: its `type` first (`ServiceAccount`, `AccessConnector`,
  `Send`), then an organization API key's client (`organization.{id}`, naming the same organization in `client_sub`,
  no `sub`), and only then a person's `sub`. An identifier that is all zeros names nobody.
- **Delegated or asserted context.** A context token is either delegated, proven by a person's, organization's or
  machine account's own token, or asserted, the calling service's own word.
- **The most specific declaration wins.** `AuthorizationDefaults` says what a service's operations demand, and
  `[Authorization]` on a handler or its class says where one differs: the handler's, then its class's, then the
  defaults.
- **A token names its service.** A token is accepted only where its `aud` names the service
  (`IServiceIdentity.Audience`, its name unless overridden); this is not a setting. A token naming several audiences is
  accepted when one is this service's.
- **Operations, not rows.** Authorization decides whether a caller may invoke an operation, not which rows it reaches.
  Filter queries by `IContext`, or by `IRowOwnership` (Bitwarden.Server.Sdk.Data.Abstractions).

## Usage

### Compose a host

A host that doesn't build on Bitwarden.Server.Sdk.Service registers the package and adds its middleware in this order,
in `Program.cs`:

```csharp
using Bitwarden.Server.Sdk.Context;

var builder = WebApplication.CreateBuilder(args);

// The authorization reads both of these; Bitwarden.Server.Sdk.Service registers them for every service.
// IServiceIdentity is the one place a service says whether it is a product service.
builder.Services.AddSingleton<IServiceIdentity>(new WidgetServiceIdentity());
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddBitwardenAuthentication();
builder.Services.AddCallerAuthorization();

// A product service also registers where a person's current standing is read (ICurrentStanding): the service that
// owns the standing provides it in its client package.

var app = builder.Build();

app.UseForwardedClientAddress();
app.UseBitwardenAuthentication();
app.UseCallerContext();
app.UseAuthorization();
app.UseCallChainCheck();

app.MapGet("/api/v1/context", (IContext context) => new CallerAnswer(context.OrganizationId, context.UserId));

app.Run();

internal sealed record CallerAnswer(Guid? OrganizationId, Guid? UserId);

// A domain service, which other services call. A product service, which people call with their own session, says true.
internal sealed class WidgetServiceIdentity : IServiceIdentity
{
    public string Name => "widget-service";

    public string Title => "Widget Service";

    public bool IsProductService => false;
}
```

| Middleware                    | Where                                | What it does                                                                                                                                                                                                                                                                                                                         |
| ----------------------------- | ------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `UseForwardedClientAddress()` | Before anything reads the connection | Takes the address and scheme from `X-Forwarded-For` and `X-Forwarded-Proto` only when a trusted proxy sent them.                                                                                                                                                                                                                     |
| `UseCallerContext()`          | After authentication                 | At a product service, refuses `400` any header only services send, then refuses a person who no longer holds what their session names: `404`, or `403` for a provider's staff member. At a domain service, believes another service's context only as its signed token says: `401` without one, `400` when malformed or disagreeing. |
| `UseCallChainCheck()`         | After authorization                  | Keeps the chain of services a call passed through, and notices a call back into this service.                                                                                                                                                                                                                                        |

Bitwarden.Server.Sdk.Service adds its exception handler, status pages, CORS and per-address rate limits between
`UseForwardedClientAddress()` and the rest, and its feature flag checks and `UseIdempotencyKeys()` after
`UseCallChainCheck()`.

Every registration but the authorization handlers and the fallback policy is `TryAdd`: register your own `IContext`,
`ICallerRole`, `ICallerProof` or `IRequestNamedOwner` first to replace it. Make a replacement a singleton that reads the
current request through `IHttpContextAccessor` and holds nothing.

Without a token, `GET /api/v1/context` answers `401` with the error code `unauthenticated`. At a product service, a
token that isn't a person's (see "Kinds of token") is refused `401`, except a credential an operation accepts.

### Declare what an operation demands

Bitwarden.Server.Sdk.Resources settles each operation mapped with `WithStandards()` and refuses at startup a declaration
that contradicts the operation. A host without it settles each endpoint with `OperationAuthorization`, as in
`WidgetEndpoints.cs`:

```csharp
using System.Reflection;
using Bitwarden.Server.Sdk.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

public static class WidgetEndpoints
{
    private static readonly AuthorizationDefaults Defaults = new()
    {
        Organization = ContextRequirement.Optional,
        ReadScope = "widgets.read",
        WriteScope = "widgets.write",
    };

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/widgets/{id}", GetWidget).Settled(reads: true);
        endpoints.MapDelete("/api/v1/shared-widgets/{id}", DeleteSharedWidget).Settled(reads: false);
        endpoints.MapGet("/api/v1/widgets/ping", Ping).Settled(reads: true);
    }

    public static string GetWidget(string id) => id;

    [Authorization(Scope = "widgets.admin", Organization = ContextRequirement.Required)]
    public static void DeleteSharedWidget(string id)
    {
    }

    [Authorization(Anonymous = true)]
    public static string Ping() => "pong";

    private static RouteHandlerBuilder Settled(this RouteHandlerBuilder builder, bool reads)
    {
        builder.Add(endpoint =>
        {
            var method = endpoint.Metadata.OfType<MethodInfo>().LastOrDefault();

            OperationAuthorization.Apply(endpoint.Metadata, OperationAuthorization.Settle(
                method?.GetCustomAttribute<AuthorizationAttribute>(inherit: true),
                method?.DeclaringType?.GetCustomAttribute<AuthorizationAttribute>(inherit: true),
                Defaults,
                reads));
        });

        return builder;
    }
}
```

- `GetWidget` demands `widgets.read` and accepts a request naming no organization. `DeleteSharedWidget` demands
  `widgets.admin` and an organization; a caller without them is refused `403`, naming what is missing. `Ping` is open
  to callers with no token.
- With `ReadScope` and `WriteScope` set, every read demands the first and everything else the second.
- `Organization`, `User` and `Provider` are each `Required`, `Optional` or `Forbidden`. Unless set, an organization is
  required, a user optional and a provider forbidden.

For a check `[Authorization]` can't express, put an attribute implementing `IAuthorizesOperation`
(Bitwarden.Server.Sdk.Resources) on a handler mapped with `WithStandards()`, or on its class. It runs after
authorization and before anything is bound or validated; refuse by throwing `ForbiddenException`.

### Require a role or permission (product services)

Roles and permissions are the person's standing now in what their session names, read through `ICallerRole`, so they
work on a product service only. Set `OrganizationRole`, `Permission` or `ProviderRole` on `[Authorization]`:

- A role is satisfied by it or any role above it (`User`, `Custom`, `Admin`, `Owner`).
- An owner or administrator holds every permission; a custom member must have been granted it.
- A role counts only in the organization the session names.

The standing comes from `ICurrentStanding`, which the service registers and `UseCallerContext()` asks before
authorization, once per request:

| The session names                                  | Asked                                                          | Refused when                                                                                 |
| -------------------------------------------------- | -------------------------------------------------------------- | -------------------------------------------------------------------------------------------- |
| An organization                                    | `MembershipAsync`: the confirmed member's role and permissions | No longer a confirmed member: `404`                                                          |
| A client organization and its provider             | `ProviderOfAsync`, then `ProviderRoleAsync` for that provider  | The provider no longer administers it, or the person is no longer its confirmed staff: `403` |
| A provider                                         | `ProviderRoleAsync`: the confirmed staff member's role         | No longer confirmed staff: `404`                                                             |
| Neither, or no person (an organization credential) | Nothing                                                        | Never                                                                                        |

The `404` is the platform's answer for an organization the person isn't a member of; the `403` is its answer when the
person is no longer the administering provider's staff. An answer whose role is `None` or not a defined value counts as
no standing and is refused the same way. Operations open to anybody ask nothing.

### Accept other callers and owners

Each of these goes on one handler:

- `[AnyScope("widgets.read", "widgets.invitations")]` admits a caller holding any one of several scopes. The operation
  then decides what each scope may ask, with `CallerScopes.Holds(principal, scope)`, passing the Bearer
  scheme's principal.
- `[AcceptsOrganizationCredential(scope)]` (product services) accepts a credential acting for an organization with
  nobody behind it: the organization's API key, which acts as its `Owner`, or a machine account's or access
  connector's token, which holds no role and reaches only what it is granted. `[AcceptsSendCredential]` accepts a
  token typed `Send` minted for one Send's link.
- `[NamesOrganization]`, `[NamesProvider]` and `[CreatesOrganization]` (product services) mark an operation about an
  organization or provider the session doesn't name. It is carried on the operation's outgoing calls, never into its
  own `IContext`.
- `[AcceptsAssertedContext(reason, callers)]` (domain services): see the next section.

Bitwarden.Server.Sdk.Resources applies `[AnyScope]` and makes the startup refusals these attributes describe. A host
that settles its own endpoints calls `OperationAuthorization` for each operation carrying one, after `Apply`:
`ApplyAnyScope`, `CheckAcceptsSendCredential`, `CheckNamesOwner` or `CheckCreatesOrganization`. Without the call
`[AnyScope]` does nothing, and the service starts with a declaration the check would have refused.

### Know what each kind of service believes

|                                | Domain service                                                                         | Product service                                                       |
| ------------------------------ | -------------------------------------------------------------------------------------- | --------------------------------------------------------------------- |
| `IContext.UserId`              | The context token's user, from another service                                         | A person's token's `sub`                                              |
| `IContext.OrganizationId`      | The context token's organization                                                       | The token's signed `organization` claim, or an API key's `client_sub` |
| `IContext.ProviderId`          | The context token's provider                                                           | A provider session's `provider` claim                                 |
| Address, device and credential | `Bitwarden-Context`, as the token signed it                                            | The connection's address, the `device` claim, the client's headers    |
| A context header               | Believed from an internal service with a valid context token; ignored from anyone else | Refused `400`, whoever sends it                                       |
| `ICallerRole`                  | Always `None`                                                                          | The person's standing now, in the organization the session names      |

The context headers are `BitwardenHeaders.All`: `Bitwarden-Organization`, `Bitwarden-User`, `Bitwarden-Provider`,
`Bitwarden-Context` and `Bitwarden-Delegation`, the context token. A domain service believes them only from another
service (a token whose `client_id` is `internal.*`), and only when the context token, of type `bitwarden-context+jwt`,
is:

- signed by a key, and issued by the issuer, that the service's bearer handler trusts;
- unexpired, and addressed (`aud`) to this service by its own name;
- issued to the caller presenting the service token (its `client_id` matches).

The calling service exchanges a context token from Identity for each callee. The context is then the token's, and a
plain header that is present must say the same. From a person's token, a Send's token or no token the headers are not
read and the context is empty. Each refusal names the header at fault in the
error's `source.header`:

| The call                                                                                        | Status | Header named           |
| ----------------------------------------------------------------------------------------------- | ------ | ---------------------- |
| Context but no context token                                                                    | `401`  | `Bitwarden-Delegation` |
| A context token that is forged, expired, for another service or caller                          | `401`  | `Bitwarden-Delegation` |
| A plain header that disagrees with the context token                                            | `400`  | That header            |
| A context header sent more than once                                                            | `400`  | That header            |
| A malformed `Bitwarden-Context` object in the token                                             | `400`  | `Bitwarden-Context`    |
| An asserted context naming a person, on its first hop, at an operation not admitting the caller | `403`  | `Bitwarden-Delegation` |

The whole exchange, from a person's request at a product service to the domain service it calls:

```mermaid
sequenceDiagram
    participant C as Person's client
    participant P as Product service
    participant I as Identity
    participant D as Domain service

    C->>P: Request with the person's session token
    Note over P: Authorization checks scope, organization, user, provider, role and permission
    P->>I: Exchange for a context token addressed to the domain service
    I-->>P: Context token, delegated from the person's token
    P->>D: Service token, Bitwarden-Delegation, plain context headers
    Note over D: Verifies the context token's signature, issuer, audience and client_id (401)
    Note over D: Plain headers must agree with the token (400)
    Note over D: Authorization checks scope and context only
    D-->>P: Response, or the standard error document
```

An asserted context naming nobody, and a delegated one, are accepted everywhere. An operation that accepts an asserted
context naming a person names the services that may send one, and why, as in `WidgetExpiryEndpoints.cs`:

```csharp
using Bitwarden.Server.Sdk.Authorization;

public static class WidgetExpiryEndpoints
{
    [AcceptsAssertedContext("The widget jobs expire widgets on their owners' behalf.", "widget-jobs")]
    [Authorization(User = ContextRequirement.Required)]
    public static void Expire(string id)
    {
    }
}
```

### Trust the proxies in front of the service

```json
{
    "ForwardedHeaders": {
        "KnownProxies": "proxy",
        "KnownNetworks": "10.0.0.0/8"
    }
}
```

- A request's address is its connection's. When the connection is a trusted proxy's and the request carries
  `X-Forwarded-For`, it is the last address there, the one that proxy added. The last `X-Forwarded-Proto` (`http` or
  `https`) from a trusted proxy is the request's scheme.
- Loopback is always trusted. A host name in `KnownProxies` is looked up again at most every 30 seconds, so a proxy
  that starts later or moves is trusted without a restart.
- A product service records this address and passes it on in `Bitwarden-Context`, which it refuses from a client, so a
  client can't choose the address its actions are recorded with.

### Notice a call back into the service

Calls between services carry `Bitwarden-Call-Chain`, the services a request passed through, believed only from another
service. A call whose chain already names this service is a re-entry: a synchronous loop-back while one of its own
requests waits, holding whatever lock or transaction it took. `UseCallChainCheck()` counts it in
`bitwarden.call.reentries`, tags the span `bitwarden.call.reentry`, logs a warning and, with `CallChain:RefuseReentry`,
refuses it `500`. Turn that on in tests and Development, so a new loop-back fails there. Identity's token endpoint and
the health, readiness and startup probes are never a re-entry.

Remove a loop-back where you can. Where it must stay, declare it on the handler with the reason; it is then counted and
logged at information, never refused, as in `WidgetTransferEndpoints.cs`:

```csharp
using Bitwarden.Server.Sdk.Authorization;

public static class WidgetTransferEndpoints
{
    [AcceptsReentry("The transfer needs the owner's current limits before it can write.")]
    public static void Transfer(string id)
    {
    }
}
```

### Validate a token from another issuer

`DiscoveredIssuerTokens` verifies an access token another OpenID Connect issuer signed: a key its discovery document
publishes, the issuer it names, the lifetime with five minutes' skew, and the type `at+jwt`. It doesn't check the
audience, so compare `aud` with your own. In `PartnerTokens.cs`:

```csharp
using Bitwarden.Server.Sdk.Authorization;

public sealed class PartnerTokens(IHttpClientFactory clients)
{
    // One per issuer: it reads the discovery document and keys once, and refreshes them.
    private readonly DiscoveredIssuerTokens _issuer =
        new(new Uri("https://identity.partner.example"), clients.CreateClient("partner-identity"));

    public async Task<string?> SubjectAsync(string token, CancellationToken cancellationToken)
    {
        var result = await _issuer.ValidateAsync(token, cancellationToken);

        // The issuer's tokens for other services are valid too: accept only those addressed to this one.
        return result.IsValid && result.ClaimsIdentity.FindAll("aud").Any(aud => aud.Value == "partner-api")
            ? result.ClaimsIdentity.FindFirst("sub")?.Value
            : null;
    }
}
```

### Test a handler without the pipeline

A test that calls a domain service's handler directly, with no host to verify a context token, sets what that check
would have left on the request: an `IVerifiedContextFeature` holding the `VerifiedContext`, as a test sets
`HttpContext.User`. `IContext` reads it only from another service, so the request's user is an internal service's
token. In `WidgetRequests.cs`, in the test project:

```csharp
using System.Security.Claims;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Http;

public static class WidgetRequests
{
    // A call from another service, as the domain service sees it once the context token is verified.
    public static HttpContext From(Guid organizationId, Guid userId)
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(InternalCaller.ClientClaim, "internal.gadget-service")],
                "Bearer")),
        };

        http.Features.Set<IVerifiedContextFeature>(new VerifiedContextFeature
        {
            Context = new VerifiedContext(
                organizationId,
                userId,
                null,
                new ContextValue(),
                "a-context-token",
                ContextToken.Delegated),
        });

        return http;
    }
}
```

An endpoint's settled `[Authorization]`, the one that demands anything, is what `OperationAuthorization.SettledIn` finds
in its metadata.

## Gotchas and constraints

- **Strip the headers only services send at the proxy.** Every proxy must remove `BitwardenHeaders.ServiceOnly` (the
  context headers and `Bitwarden-Call-Chain`) from what clients send. A product service refuses them anyway; a domain
  service reached through a public entry point relies on the proxy.
- **Name only the proxies in front of the service**, and keep `KnownNetworks` as narrow as their network. Each must add
  the address it took the request from last in `X-Forwarded-For`. Behind a proxy that isn't trusted, every request
  carries the proxy's address.
- **A context is not a permission.** It says whom a call concerns. An asserted context is only the calling service's
  word, so a service still enforces its own access rules.
- **Tokens and contexts carry identifiers and scopes only.** Never put a key or an encrypted value in a context. Vault
  Data reaches a service only as Protected Data, in request bodies, and never in a header that reaches logs;
  authorization never reads it.
- **Audit and targeting fields don't authorize.** `IContext.Credential`, `RecordedUserId` and `RecordedProviderId` are
  for audit records, and `FlagSubjectKind`, `FlagSubjectKey`, `UserOrganizationIds`, `ClientVersion` and
  `ClientVersionIsPrerelease` for feature flag targeting only: never let any of them drive authorization, a row filter
  or a cache. The same goes for the `FlagSubject` and `ClientHeaders` this package reads them with.
- **Nothing that touches a caller's data should set `Anonymous`.**
- **Set both `ReadScope` and `WriteScope`.** An operation that isn't open to anybody must demand a scope: one that
  declares none, in a service without them, refuses to start.
- **A role, a permission and `Anonymous` count on the handler only,** never inherited from its class. A role or a
  permission declared on a class is refused when the operation is settled; an `Anonymous` there is ignored.
- **An `[Authorization]` that is never settled refuses every request with `500`.** It yields no requirement, and
  ASP.NET Core can't build a policy from none. Settle each operation with `WithStandards()` or `OperationAuthorization`.
- **The caller's proof is read from the `Authorization` header.** At a product service `ICallerProof` answers with the
  bearer token in that header. If your `OnMessageReceived` takes the token from anywhere else, such as the query
  string, register your own `ICallerProof` first: the default one then offers nothing, or a header value nobody
  validated.
- **Read a role only where the standing was read.** On a product service, `ICallerRole` throws for a person's session
  whose standing wasn't resolved: an operation open to anybody, or code outside the request pipeline. It never falls
  back to the session's role claims.
- **A role on a domain service refuses every call.** There `ICallerRole` answers `None`, so an operation demanding a
  role refuses every call `403`. The package doesn't refuse such a declaration at startup: authorize a domain service
  by scope and context instead.
- **Extra audiences reach every endpoint.** Audiences you add to the bearer options are accepted at every endpoint: if
  only one surface should accept an extra audience, check `aud` yourself on the other operations (an
  `IAuthorizesOperation`), or host that surface in its own service.
- **`DiscoveredIssuerTokens` doesn't check the audience.** If the issuer sets one, compare `aud` with the value you
  expect before trusting the token. It requires HTTPS unless you pass `requireHttps: false`; pass the bearer options'
  `RequireHttpsMetadata`, which only development turns off.
- **`CallerScopes.Holds` and `InternalCaller.Is` read the principal you pass.** They don't filter identities: in a
  host with another scheme, pass the Bearer scheme's principal, not every identity on `HttpContext.User`.
- **Name every identity you put on a request yourself.** A principal your own code or another scheme sets proves nothing
  until its authentication type is in `CallerAuthorizationOptions.TrustedAuthenticationTypes`. Add only one your
  service checked itself.
- **A token callback can't waive the person check.** On a product service, a principal your own `OnMessageReceived`,
  `OnTokenValidated` or `OnAuthenticationFailed` accepts with `Success()` is still refused when it names no person; only
  your refusal ends the check. A `Success()` in `OnMessageReceived` or `OnAuthenticationFailed` also skips or overrides
  the scheme's own token validation, so set `Token` in `OnMessageReceived` instead unless you validate the credential
  yourself.
- **A proxy setting that fails trusts nobody.** A host name in `KnownProxies` that can't be looked up trusts nobody,
  and a network that doesn't parse is ignored.
- **Production code never sets `IVerifiedContextFeature`.** It is for a test that calls a handler without the pipeline.
  In a host, the context-header middleware discards whatever an earlier step set, so only a verified context token is
  believed.
- **Not AOT-compatible.**

## Types

| Type                                                                                                                                                 | Purpose                                                                    |
| ---------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------- |
| `AuthorizationAttribute`, `AuthorizationDefaults`, `ContextRequirement`                                                                              | What an operation demands: a scope, and an organization, user and provider |
| `OperationAuthorization`                                                                                                                             | Settles an operation's declarations into the one requirement checked       |
| `OrganizationRole`, `OrganizationPermission`, `ProviderRole`, `ICallerRole`                                                                          | Roles and permissions, from a person's current standing (product services) |
| `ICurrentStanding`, `MemberStanding`                                                                                                                 | Where a product service reads a person's current standing                  |
| `AnyScopeAttribute`, `CallerScopes`                                                                                                                  | An operation reachable with any one of several scopes                      |
| `AcceptsOrganizationCredentialAttribute`, `AcceptsSendCredentialAttribute`, `SendCredential`                                                         | Credentials other than a person's session (product services)               |
| `NamesOrganizationAttribute`, `NamesProviderAttribute`, `CreatesOrganizationAttribute`, `INamesOrganization`, `INamesProvider`, `RequestNamedOwners` | Owners an operation names that the session doesn't (product services)      |
| `AcceptsAssertedContextAttribute`                                                                                                                    | Callers whose own word for a person an operation accepts (domain services) |
| `InternalCaller`                                                                                                                                     | Whether the caller is another service                                      |
| `IVerifiedContextFeature`, `VerifiedContextFeature`, `VerifiedContext`                                                                               | The verified context of a call from another service, kept on the request   |
| `FlagSubject`, `ClientHeaders`                                                                                                                       | Whom a token's feature flags are for, and what a client says of itself     |
| `DiscoveredIssuerTokens`                                                                                                                             | Verifies an access token another OpenID Connect issuer signed              |
| `CallChainOptions`, `AcceptsReentryAttribute`, `CallReentryException`                                                                                | Calls back into a service while its own request waits                      |
