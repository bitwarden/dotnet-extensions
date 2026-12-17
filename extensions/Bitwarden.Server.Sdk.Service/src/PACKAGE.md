# Bitwarden.Server.Sdk.Service

**Audience:** engineers writing a Bitwarden .NET service.

## About

The package a Bitwarden .NET service references. A service derives one class from `Service`, gives
it an identifier and a title, and maps its endpoints as minimal APIs; `Service` does the rest of
startup.

A service references this package alone. It brings these packages, and registers them in the order security needs:

| Package                                                                                                                                                                  | What it gives a service                                                              |
| ------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------ |
| [Resources](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Resources/src/PACKAGE.md)                                           | Resource documents, the standard endpoints, querying and bulk operations.            |
| [Errors](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Errors/src/PACKAGE.md)                                                 | The error document and the exceptions that produce it.                               |
| [Authentication](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Authentication/src/PACKAGE.md)                                 | Bearer token validation.                                                             |
| [Authorization](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Authorization/src/PACKAGE.md)                                   | Scopes, context requirements, roles, trusted proxies and the call-chain check.       |
| [Context](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Context/src/PACKAGE.md)                                               | `IContext`, whom a request concerns, the context headers and the request memo.       |
| [RateLimiting](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.RateLimiting/src/PACKAGE.md)                                     | Per-address request limits.                                                          |
| [Http](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Http/src/PACKAGE.md)                                                     | Outbound clients guarded against SSRF, and the internal TLS settings.                |
| [Idempotency](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Idempotency/src/PACKAGE.md)                                       | At-most-once writes from other services that send an `Idempotency-Key`.              |
| [Idempotency.Abstractions](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Idempotency.Abstractions/src/PACKAGE.md)             | The `Idempotency-Key` header, valid keys, and naming work so its retries reuse keys. |
| [Sagas](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Sagas/src/PACKAGE.md)                                                   | `[SpansServices]`, declaring how an operation whose writes span services recovers.   |
| [Data.Abstractions](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Data.Abstractions/src/PACKAGE.md)                           | `IRowOwnership`, the owner a restricted query is narrowed to.                        |
| [Resources.Caching.Abstractions](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Resources.Caching.Abstractions/src/PACKAGE.md) | The service-owned cache's key formats.                                               |
| [Service.Abstractions](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Service.Abstractions/src/PACKAGE.md)                     | `IServiceExtension`, for a package that extends every service referencing it.        |
| [HealthChecks](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.HealthChecks/src/PACKAGE.md)                                     | Health checks and their tags.                                                        |
| [Features](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Features/src/PACKAGE.md)                                             | Feature flags: `IFeatureService` and `[RequireFeature]`.                             |
| [Infrastructure](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Infrastructure/src/PACKAGE.md)                                 | The infrastructure a service declares, which `--emit-infrastructure` writes.         |

All are `Bitwarden.Server.Sdk.*`. It also brings ASP.NET Core's OpenAPI generator, an embedded
documentation UI and the OpenTelemetry exporter and instrumentation.

## Installing

```bash
dotnet add package Bitwarden.Server.Sdk.Service --prerelease
```

## Key concepts

- **`Service` owns startup, in a fixed order,** because the order of registration and middleware is
  security-relevant. A service fills in only the hooks it needs; see
  [Defining a service](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/defining-a-service).
- **There are three kinds of service:** a domain service (the default), a product service and a
  product domain service. They differ in who calls them and what they believe about a request; see
  [Choose the kind of service](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/defining-a-service#choose-the-kind-of-service).
- **A resource** is a record deriving from `Resource`, which handlers take and return wrapped in a
  document; see [Payload shape](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/payload-shape). Each handler carries one
  standard attribute; see [Verbs](https://contributing.bitwarden.com/contributing/server-sdk/operations/verbs).
- **Bitwarden services are zero knowledge:** they store and synchronize Vault Data only as Protected
  Data, encrypted on the client. Nothing in this package decrypts an encrypted value. A resource
  declares an encrypted member with `[Encrypted(maxLength)]` (Resources).

## Getting started

In the project file of a `Microsoft.NET.Sdk.Web` project, turn on the request delegate generator and XML documentation.
A handler documents only what a caller sends, not the services it takes, so `CS1573` is off as well
as `CS1591`:

```xml
<PropertyGroup>
  <EnableRequestDelegateGenerator>true</EnableRequestDelegateGenerator>
  <InterceptorsNamespaces>$(InterceptorsNamespaces);Microsoft.AspNetCore.Http.Generated;Microsoft.AspNetCore.OpenApi.Generated</InterceptorsNamespaces>
  <GenerateDocumentationFile>true</GenerateDocumentationFile>
  <NoWarn>$(NoWarn);CS1591;CS1573</NoWarn>
</PropertyGroup>
```

Then `Program.cs` is a service, a resource and an operation. Types named `Widget...` are the
service's own:

```csharp
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources;
using Bitwarden.Server.Sdk.Service;
using static Bitwarden.Server.Sdk.Resources.StandardResponses;

new WidgetService(args).Run();

internal sealed class WidgetService(string[] args) : Service("widget-service", "Widget Service", args)
{
    protected override AuthorizationDefaults Authorization => new()
    {
        Organization = ContextRequirement.Optional,
        ReadScope = "widgets.read",
        WriteScope = "widgets.write",
    };

    protected override void ConfigureServices(IServiceCollection services)
    {
        // Lets your XML comments reach the OpenAPI document.
        services.AddOpenApi();
        services.AddSingleton<IWidgetStore, WidgetStore>();
    }

    protected override void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        WidgetsEndpoints.Map(endpoints);
}

/// <summary>
/// A widget.
/// </summary>
public sealed record Widget : Resource
{
    /// <summary>
    /// What the widget is called.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The person's notes, encrypted on their device. The service stores them as they arrive.
    /// </summary>
    [Encrypted(10_000)]
    public string? Notes { get; init; }
}

[ApiTag(Description = "Widgets, which a person keeps.")]
public static class WidgetsEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGroup("api/v1/widgets").WithStandards().MapGet("{id}", GetWidget);

    /// <summary>
    /// Get a widget
    /// </summary>
    [StandardReadOne]
    public static async Task<ResourceDocument<Widget>> GetWidget(
        string id, IWidgetStore store, CancellationToken cancellationToken) =>
        ReadOneResponse(await store.FindAsync(id, cancellationToken)
            ?? throw new NotFoundException("widget", id));
}
```

Run it and open its address: `/` redirects to the documentation UI. Every operation but the
documentation and health probes answers `401` until the caller sends a token from the Identity
service named in `Authentication:Schemes:Bearer:Authority`.

## Run several services in one process

For the smallest installs, `SingleProcessHost` runs several services in one process, each in its own DI container,
behind one web server. A service is written as usual and doesn't know it shares the process. The host builds each
service through its normal startup, gives it its own settings, and passes each request to the service listening on
the port it arrived on.

In `Program.cs`:

```csharp
using Bitwarden.Server.Sdk.Service.SingleProcess;
using Microsoft.Extensions.Configuration;

await using var host = SingleProcessHost.Build(
    args,
    [
        new SingleProcessService(new IdentityService(args), settings => settings.AddJsonFile("identity.json")),
        new SingleProcessService(new VaultService(args), settings => settings.AddJsonFile("vault.json")),
    ]);

await host.RunAsync();
```

- **Give each service its own settings.** Give each its own source, such as its own settings file, which wins over
  the service's own sources. Every service also reads the process environment, the process arguments and the
  `appsettings*.json` files in the content root, so keep there only what every service shares.
- **Each service listens on its own fixed ports,** where its settings say (`Kestrel:Endpoints`, `urls`, or
  `http_ports` and `https_ports`). Port 0 is refused. An HTTPS address serves the service's own certificate (its
  endpoint's, `Tls:ServerCertificate`, or `Kestrel:Certificates:Default`), taken only from the service's own
  settings: one with none there is refused, even when the shared settings hold one, since any service could
  answer with that.
- **Every service is built before any starts,** so a service's subscriptions and command queues exist before another
  sends. The web server starts before the services, so a service that calls another as it starts reaches it: each
  service is served once it has started, and until then its requests get 503.
- **The `compose` callback**, `SingleProcessHost.Build`'s third argument, runs on each service's registrations after
  the service's own: share one instance among the services there, as `(services, _) => services.AddSingleton(shared)`.
- **A service that fails to start stops every service already started,** and the host fails with its error. A
  service that stops on its own stops the host. Stopping cuts off requests still open after the shutdown timeout
  (`shutdownTimeoutSeconds`, 30 by default).

```mermaid
sequenceDiagram
    participant Host as Single-process host
    participant Identity as Identity service
    participant Vault as Vault service
    participant Server as Web server
    Host->>Identity: Build, with its own settings
    Host->>Vault: Build, with its own settings
    Host->>Server: Start, on every service's addresses
    par Every service at once
        Host->>Identity: Start
    and
        Host->>Vault: Start
        Vault->>Server: A call to Identity, as Vault starts
        Server-->>Vault: 503 until Identity has started
    end
    Server->>Vault: A request on Vault's port
```

## Gotchas and constraints

- **Declare an operation whose writes span services.** `Service` notices an operation that writes to
  another service and anywhere else without declaring, with `[SpansServices]` (Sagas), how it
  handles a failure part way. It logs a warning and counts the operation in
  `bitwarden.operation.spans`. With `SpansServices:RefuseUndeclared` on (default `false`) it also
  refuses the write, as an unexpected failure; turn it on in tests and Development.
  `[SpansServicesUnhandled]` admits a known defect: logged and counted as loudly, never refused.
  This check is the innermost of the platform's middleware, inside idempotency keys, so a replayed
  answer isn't counted.
  [Sagas](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Sagas/src/PACKAGE.md) describes the shapes to choose from.
- **A write is done at most once only when its operation is marked `[AcceptsIdempotencyKey]`.**
  `Service` turns on
  [Idempotency](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Idempotency/src/PACKAGE.md)
  for every service, after authorization and the feature-flag checks, so a refusal is never
  recorded. Idempotency's
  [Opt an operation in](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Idempotency/src/PACKAGE.md#opt-an-operation-in)
  shows how, and its PACKAGE.md lists the `Idempotency:*` settings.
- **Outside `Development`, every service needs `Idempotency:Secret`.** `Service` registers `IdempotencySecret`
  ([Idempotency.Abstractions](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Idempotency.Abstractions/src/PACKAGE.md)),
  which its own operations (a message handler, an outbox handler, a shared job or a retry loop) derive their keys
  with, read as the host starts. Unset, or the development secret, the service fails to start, naming the setting.
- **A check tagged `HealthCheckTags.Monitoring` never fails readiness.** `Service` leaves it out of
  the readiness probe and publishes its status as the `bitwarden.health.status` metric (0 healthy,
  1 degraded, 2 unhealthy), with a log line on each change: alert on that.
- **Feature flags switch the service cache off.** `Service` registers the service cache's switches
  (`IServiceCacheSwitches`) from the flags `ServiceCacheFlags` names, for the cache a service owns and those its
  clients read: `disable-service-cache` (and `.{service}`, `.{service}.{type}`) stops reading and filling, and
  `disable-service-cache-write-guard` at the same levels lets a change commit when Redis can't be told of it, an
  emergency switch. Each is `false` unless set.
  [Resources.Caching](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Resources.Caching/src/PACKAGE.md#switch-caching-off-in-an-incident)
  says what each does.
- **Roles don't work in a domain service,** and startup doesn't refuse a role requirement there; see
  [Authentication and authorization](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/authentication-and-authorization#things-to-know).
- **The documentation UI's token URL** is `{url}/connect/token` from `Service:PublicIdentityUrl`, or
  else from `Authentication:Schemes:Bearer:Authority`, `globalSettings:baseServiceUri:internalIdentity`
  or `globalSettings:baseServiceUri:identity`, the first set. With none, the OpenAPI document has no
  OAuth2 scheme.

## Developer guide

The [developer guide](https://contributing.bitwarden.com/contributing/server-sdk/)
covers writing a service with this package and Resources, one topic per page.

Running a service:

- [Defining a service](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/defining-a-service): the `Service` class, its hooks, the middleware order and the three kinds of service.
- [Authentication and authorization](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/authentication-and-authorization): scopes, context requirements, roles and token audiences.
- [Context](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/context): whom a call between services concerns, and how a service knows to believe it.
- [Configuration and self-hosting](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/configuration-and-self-hosting): settings, self-hosted installs, feature flags and the config resource.
- [Network and request limits](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/network-and-request-limits): trusted proxies, per-address rate limits and browser origins.
- [Outbound HTTP](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/outbound-http): calls guarded against SSRF, and internal TLS.
- [Observability and health](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/observability-and-health): traces, metrics, logs, re-entries and health probes.
- [Caching and extensions](https://contributing.bitwarden.com/contributing/server-sdk/running-a-service/caching-and-extensions): the request memo, cached reads and lists, and extending the platform from a package.

Contracts:

- [OpenAPI](https://contributing.bitwarden.com/contributing/server-sdk/contracts/openapi): the generated document, the documentation UI and committing the contract.
- [API paths](https://contributing.bitwarden.com/contributing/server-sdk/contracts/api-paths)
- [Breaking changes and versioning](https://contributing.bitwarden.com/contributing/server-sdk/contracts/breaking-changes-and-versioning)
- [Unrecognized fields, query parameters, and headers](https://contributing.bitwarden.com/contributing/server-sdk/contracts/unrecognized-fields-query-parameters-and-headers)
- [Deprecation](https://contributing.bitwarden.com/contributing/server-sdk/contracts/deprecation)

Payloads and responses:

- [Payload shape](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/payload-shape)
- [JSON](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/json): dates, enumerations and free-form values.
- [Naming conventions](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/naming-conventions)
- [Standard fields](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/standard-fields)
- [Content negotiation](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/content-negotiation)
- [Standard responses](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/standard-responses)
- [Request validation](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/request-validation)
- [Errors](https://contributing.bitwarden.com/contributing/server-sdk/payloads-and-responses/errors)

Operations:

- [Verbs](https://contributing.bitwarden.com/contributing/server-sdk/operations/verbs)
- [Creating resources](https://contributing.bitwarden.com/contributing/server-sdk/operations/creating-resources)
- [Reading resources](https://contributing.bitwarden.com/contributing/server-sdk/operations/reading-resources)
- [Updating resources](https://contributing.bitwarden.com/contributing/server-sdk/operations/updating-resources)
- [Partial updates](https://contributing.bitwarden.com/contributing/server-sdk/operations/partial-updates)
- [Optimistic concurrency](https://contributing.bitwarden.com/contributing/server-sdk/operations/optimistic-concurrency)
- [Deleting resources](https://contributing.bitwarden.com/contributing/server-sdk/operations/deleting-resources)
- [Acting upon resources](https://contributing.bitwarden.com/contributing/server-sdk/operations/acting-upon-resources)

Querying:

- [Filtering](https://contributing.bitwarden.com/contributing/server-sdk/querying/filtering)
- [Paging](https://contributing.bitwarden.com/contributing/server-sdk/querying/paging)
- [Sorting](https://contributing.bitwarden.com/contributing/server-sdk/querying/sorting)
- [Sparse fieldsets](https://contributing.bitwarden.com/contributing/server-sdk/querying/sparse-fieldsets)
- [Advanced queries](https://contributing.bitwarden.com/contributing/server-sdk/querying/advanced-queries)

Bulk and asynchronous work:

- [Bulk operations](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/)
    - [Targeting](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/targeting)
    - [Per-resource rules](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/per-resource-rules)
    - [All-or-nothing and best-effort](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/all-or-nothing-and-best-effort)
    - [Synchronous and asynchronous](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/synchronous-and-asynchronous)
    - [Bulk responses](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/bulk-responses)
    - [Bulk creates](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/bulk-creates)
    - [Bulk updates](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/bulk-updates)
    - [Bulk replaces](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/bulk-replaces)
    - [Bulk deletes](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/bulk-deletes)
    - [Bulk actions](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/bulk-operations/bulk-actions)
- [Jobs](https://contributing.bitwarden.com/contributing/server-sdk/bulk-and-asynchronous-work/jobs)
