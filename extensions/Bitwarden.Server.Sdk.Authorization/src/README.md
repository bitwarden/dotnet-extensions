# Bitwarden.Server.Sdk.Authorization

**Audience:** engineers changing this package.

Context authorization for Bitwarden services: who may call an operation, on whose behalf, and for which owner. See
[PACKAGE.md](PACKAGE.md) for how to use it.

## What belongs here

Deciding whom a request concerns and whether its caller may invoke the operation: filling `IContext`, believing or
refusing the context headers, the requirements an operation declares and the checks behind them, trusted proxies and
the call chain. Validating the bearer token itself is Bitwarden.Server.Sdk.Authentication's, with one exception:
`DiscoveredIssuerTokens` verifies an access token from an issuer the service's own authentication doesn't trust. The
error document is Bitwarden.Server.Sdk.Errors'. Which rows a caller reaches is the service's, not this package's.

## How it works

- **Product or domain.** `IServiceIdentity.IsProductService` picks where the context comes from, read when each
  registration is first resolved.
  `CurrentContext` reads the session at a product service and the verified context at a domain service: the
  `VerifiedContext` that `ContextHeaders` puts in the request's features as an `IVerifiedContextFeature`. The feature
  is public so a test can stand in for the middleware, as it sets `HttpContext.User`. `ContextHeaders` clears it before
  anything else, and `CurrentContext` and `CallerProof` read it only for an internal service's call, so in a host only
  a verified context token is believed. `CallerDelegation` verifies the context token. Every service
  registers `PersonSessionTokens`, which at a product service fails a token that isn't a person's at authentication,
  and `RequestNamedOwner`, which answers only on an operation that names an owner.
- **Believed identities and kinds of token.** Every reader of identity, scope or context in this package goes through
  `CallerSession`, which keeps only identities of a trusted authentication type: `Bearer`, which `BearerSessionIdentity`
  sets on the Bearer scheme's identity, and those in `CallerAuthorizationOptions`. `TokenClients` reads which kind of
  client a token was issued to, in the server's own order (`type`, then the `organization.` client and its
  `client_sub`, then `sub`), and refuses an all-zero identifier. `FlagSubject` reads the kind from `type` alone for
  feature flag targeting, as the server's feature flag context does, so an organization's API key, which carries
  `client_type`, is a `User` in its organization. It shares `TokenClients.OrganizationOf` and
  `TokenClients.Identifier`. The public `CallerScopes` and
  `InternalCaller` read the principal they are given.
- **Stateless singletons.** `IContext` and the other replaceable services are singletons, because a scoped instance
  captured by something longer-lived, such as an Entity Framework model, would answer for whichever request built it.
  The authorization handlers are scoped, and so is `IOrganizationCreation`, the one replaceable service that isn't a
  singleton.
- **One settled requirement.** ASP.NET Core composes authorization requirements as _and_, so an operation could
  tighten its class but never relax it. `OperationAuthorization.Settle` folds the defaults, the class and the handler
  into one `AuthorizationAttribute` marked settled, and only a settled attribute yields a requirement
  (`GetRequirements`). `Apply` adds `AllowAnonymousAttribute` for `Anonymous`, because the authorization middleware
  challenges an unauthenticated caller before any requirement runs.
- **Audiences.** `ServiceAudience` post-configures the bearer options to add `IServiceIdentity.Audience` to the valid
  audiences and turn audience validation on, after any service's own configuration.
- **Middleware order.** `UseCallerContext` reads `IServiceIdentity.IsProductService` once, as the pipeline is built,
  and adds `ContextRefusal` then `CurrentStandingCheck` (product services) or `ContextHeaders` (domain services), after
  authentication and before authorization. Authentication never answers a request, so `ContextRefusal`'s answer doesn't
  depend on the token. `CallChainCheck` runs after authorization, so an operation naming its own scheme has
  authenticated its caller before the chain is believed.

    ```mermaid
    flowchart LR
        request["Caller's request"] --> proxy["Trusted-proxy address<br/>(ForwardedClientAddress)"]
        proxy --> authentication["Token validation<br/>(authentication)"]
        authentication -->|product service| refusal["Service-only header refusal<br/>(ContextRefusal)"]
        refusal --> standing["Current standing<br/>(CurrentStandingCheck)"]
        authentication -->|domain service| context["Context token<br/>(ContextHeaders)"]
        standing --> authorization["Operation's requirements<br/>(authorization)"]
        context --> authorization
        authorization --> chain["Re-entry check<br/>(CallChainCheck)"]
        chain --> operation["Operation<br/>(endpoint)"]
    ```

- **Current standing.** `CurrentStandingCheck` asks `ICurrentStanding` once per request and puts the answer on the
  request as a `CallerStanding` feature, which `CallerRole` reads; `ICallerRole` stays synchronous for its many callers.
  The middleware is constructed when the pipeline is built, so a product service without an `ICurrentStanding` fails
  at startup. `ContextRequirementsHandler` and `AnyScopeHandler` refuse a person's session naming an organization or
  provider whose standing wasn't resolved, such as one authenticated by a scheme the middleware didn't see.
  `PersonSessionTokens` hooks the Bearer scheme's `Events.OnTokenValidated`, and `Events.OnMessageReceived` and
  `Events.OnAuthenticationFailed` too, because a `Success()` in either ends authentication without a validated token.
  The scheme calls those callbacks only through `JwtBearerEvents.MessageReceived`, `TokenValidated` and
  `AuthenticationFailed`. So a product service whose scheme sets `EventsType`, or whose `Events` is a subclass that
  overrides any of them, stops once the host has started
  (`PersonSessionTokensCheck`): after the hosted services, which a scheme's settings may depend on.
- **No internals for other packages.** Other packages are released apart from this one, so they use only its public
  API: `OperationAuthorization.SettledIn` to find an endpoint's settled requirement, and `IVerifiedContextFeature` to
  set a verified context in a test. `InternalsVisibleTo` names only this package's own tests.
- **Refusal reasons.** `AuthorizationResultHandler` returns a reason only from this package's own handlers; another
  handler's could name a resource.
- **Refusals.** `ErrorDocument` writes the standard error document for `AuthorizationResultHandler`,
  `ContextHeaders.RefuseAsync` and `CurrentStandingCheck`, with the host's JSON options, by reflection, which is why
  the package is not AOT-compatible. `AddCallerAuthorization` replaces the framework's result handler, which
  `AddAuthorization` registers and which refuses with a bare status, but keeps one the service registered itself.

## Testing

Every type with logic has a test class of the same name in `tests/Bitwarden.Server.Sdk.Authorization.Tests`. The
middleware is also tested inside a whole service host, in Bitwarden.Server.Sdk.Service's tests.

```bash
dotnet test --project extensions/Bitwarden.Server.Sdk.Authorization/tests/Bitwarden.Server.Sdk.Authorization.Tests
```

A change must keep:

- **Closed by default.** An operation that says nothing is authenticated, and a requirement that can't be checked is
  refused, never skipped.
- **Refusal before belief.** A context that is malformed, unsigned, or disagrees with its token is refused whole.
- **One settled requirement per operation.** Declarations compose by overriding, never by adding requirements.
- **No secret in a refusal.** A message names the requirement or the header at fault, never a token or its claims.
