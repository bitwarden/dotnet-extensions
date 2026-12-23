# Bitwarden.Server.Sdk.Resources

**Audience:** engineers writing the API of a Bitwarden service: its resources and the operations on
them.

## About

The API conventions Bitwarden's .NET services share. You declare a resource as a C# record and map
handlers as ASP.NET Core minimal APIs with one standard attribute each, and the package gives you
the documents, binding and validation, the error document, querying, bulk operations and the
OpenAPI description of all of these.

The package references Bitwarden.Server.Sdk.Authorization, Bitwarden.Server.Sdk.Context,
Bitwarden.Server.Sdk.Errors, Bitwarden.Server.Sdk.Environment and Microsoft.AspNetCore.OpenApi.

## Installing

```bash
dotnet add package Bitwarden.Server.Sdk.Resources
```

A service installs Bitwarden.Server.Sdk.Service instead, which brings this package and makes every
setup call but `WithStandards()`. A host without Service follows
[Set up a host without Service](#set-up-a-host-without-service).

## Configuration

The package reads no settings of its own. `[SelfHostedOnly]` and `[NotSelfHostedOnly]` follow
`IBitwardenEnvironment.SelfHosted`, which comes from `globalSettings:selfHosted`.

## Key concepts

- **A resource and its document.** `Resource`, `ResourceDocument<T>` and the list documents wrap and
  unwrap the envelope (`data`, `attributes`, `meta`), so a handler works with plain records.
- **Standard operations.** `[StandardCreate]`, `[StandardReadOne]` and the rest, applied by
  `WithStandards()`, bind and validate the request before the handler runs, set the status and
  `Location`, name the operation and settle its authorization.
- **Startup checks.** A handler mapped against its attribute or an operation identifier used twice
  stops the service at startup, every problem listed at once.
- **Paging.** A list takes `PageNumber` and `PageSize` parameters and builds its page with
  `new Page(pageNumber, pageSize)`. A page holds at most 200 (`Page.MaximumSize`) unless the
  operation declares another maximum with `[MaximumPageSize(1000)]` on its `PageSize` parameter, as
  a list a client reads whole may; binding, the farthest page a caller may ask for and the OpenAPI
  document follow it.
- **Paging by cursor.** A list that pages by position takes `PageSize` and `PageAfter` parameters and
  builds a `CursorPage` from them. `query.Page(page, sort, row => row.Id)` narrows the query to the
  rows after the cursor, orders it and reads one row more than the page holds. `rows.ToCursorPage(page,
  sort, row => row.Id, map)` keeps the page and issues the cursor for the next one when more rows
  follow. The last argument to `Page` is the tie-break: a unique field that orders rows sharing every
  sort value.
- **The standard error document** is written for every refusal and every exception.
- **Zero knowledge.** Bitwarden services store and synchronize Vault Data only as Protected Data,
  encrypted on the client. `[Encrypted(maxLength)]` marks a member that holds it, and replaces the
  default string limit with the bound it declares, which validation enforces and the OpenAPI
  document publishes as `maxLength`. With `WellFormed = true` it also checks the value's shape
  through the `IEncryptedStringFormat` the service registers: by default, one based on the Bitwarden
  server's check. Nothing in the package decrypts or logs an encrypted value.

## Getting started

A resource and the endpoints that create and read it, in `WidgetsEndpoints.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources;
using static Bitwarden.Server.Sdk.Resources.StandardResponses;

public sealed record Widget : Resource
{
    [StringLength(100)]
    public required string Name { get; init; }

    // Protected Data, encrypted on the person's device. The service never decrypts it.
    [Encrypted(10_000)]
    public string? Notes { get; init; }
}

[ApiTag(Description = "Widgets, which a person keeps.")]
public static class WidgetsEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var widgets = endpoints.MapGroup("api/v1/widgets").WithStandards();
        widgets.MapPost("", CreateWidget);
        widgets.MapGet("{id}", GetWidget);
    }

    /// <summary>
    /// Create a widget
    /// </summary>
    [StandardCreate]
    public static async Task<ResourceDocument<Widget>> CreateWidget(
        ResourceDocument<Widget> request, IWidgetStore store, CancellationToken cancellationToken) =>
        CreateResponse(await store.AddAsync(request.Data, cancellationToken));

    /// <summary>
    /// Get a widget
    /// </summary>
    [StandardReadOne]
    public static async Task<ResourceDocument<Widget>> GetWidget(
        string id, IWidgetStore store, CancellationToken cancellationToken) =>
        ReadOneResponse(await store.FindAsync(id, cancellationToken) ?? throw new NotFoundException("widget", id));
}
```

A name over 100 characters is refused `422` before the handler runs, a create answers `201` with
`Location`, and a widget that doesn't exist answers `404` in the standard error document. The
service calls `WidgetsEndpoints.Map` once, when it maps its endpoints.

## Set up a host without Service

In `Program.cs`:

```csharp
using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Resources;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddStandardErrors();
builder.Services.AddProblemDetails();
builder.Services.AddStandardEndpoints();
builder.Services.AddSingleton(new AuthorizationDefaults { ReadScope = "widgets.read", WriteScope = "widgets.write" });
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(EnumValues.Naming));
    options.SerializerOptions.Converters.Add(new ResourceDocumentJsonConverterFactory());
});
builder.Services.AddEncryptedStringFormat();
builder.Services.AddOpenApi(options => options.DescribeResources());

var app = builder.Build();

app.UseExceptionHandler();
app.UseStandardStatusCodePages();
WidgetsEndpoints.Map(app);
app.MapOpenApi();

// Once every endpoint is mapped: stops the host if any of them breaks a standard.
app.RequireStandards();

app.Run();
```

- `AddStandardErrors` turns any exception into the error document, and `UseStandardStatusCodePages`
  answers a bare failure status, such as a routing `404`, with it.
- `AddEncryptedStringFormat` registers the check `[Encrypted(WellFormed = true)]` makes. An
  `IEncryptedStringFormat` the host registered before it is kept; one registered after it wins.
- `ConfigureHttpJsonOptions` sets the wire format. Without `ResourceDocumentJsonConverterFactory` a resource has no
  `attributes` object, and a valid create is refused.
- `AuthorizationDefaults` holds the scopes a read and a write demand. `RequireStandards()` stops a host with an operation
  that isn't open to anybody and demands no scope.
- Such a host also needs what Service sets up: authentication and caller authorization, as in
  [Compose a host](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Authorization/src/PACKAGE.md#compose-a-host),
  and `IBitwardenEnvironment`.

## Gotchas and constraints

- **A page built with an initializer holds at most 200**, whatever `[MaximumPageSize]` the
  operation declares: `new Page { Number = pageNumber, Size = pageSize }` reads the size as a
  number. Build it with `new Page(pageNumber, pageSize)` (or `new CursorPage(pageSize)`), which
  carries the declared maximum.

- **`Page` and `ToCursorPage` take the same sort and tie-break.** The cursor is built from them, so a
  different one in either call issues a cursor the next request refuses or reads wrongly.
- **A sort field or tie-break that can be null, or is a `float`, cannot be paged by cursor.** `Page`
  throws `InvalidOperationException` for it. A field marked `[Sortable]` can be one, so a list that
  pages by cursor must not offer such a field.
- **A cursor is readable and not signed.** It holds the last row's value for each sort field and for
  the tie-break, so page only by values the caller may see. It records the sort it was issued under
  and is refused under another, but it doesn't record the filters. Apply the operation's filters and
  its authorization to the query before `Page`, on every request.
- **A resource's own string member holds at most 255 characters** unless it declares `[StringLength]`, `[MaxLength]` or
  `[Encrypted]`. A longer value is refused `422`. A string in a nested object has no default limit.
- **`[Encrypted(WellFormed = true)]` needs an `IEncryptedStringFormat`.** Validation resolves it from
  the request's services, and throws `InvalidOperationException` when none is registered. Service
  registers one; a host built without it calls `AddEncryptedStringFormat()`.
- **The shape check isn't proof of ciphertext.** It can't tell real ciphertext from random bytes of
  the right shape: it keeps out plaintext a client sent by mistake, not a client that means to send
  something else.
- **A handler that takes a bare `Query` parameter**, on any endpoint, stops the service at startup:
  its filter would reach the handler unchecked. Take a `Search<T>` on a `[StandardSearch]`
  operation, or the bulk request on its `[StandardBulk...]` operation.
- **A request to a `[StandardBulk...]` operation names or carries at most 1,000 resources.** One with more in `ids` or
  `data` is refused `422`. An operation sets a lower limit with `BulkRequests.RequireAtMost`.
- **A handler that takes only an `HttpContext` is refused at startup** in a group mapped `WithStandards()`. C# maps it as a
  `RequestDelegate`, which hides its attributes, so cast it: `MapGet("export", (Delegate)Export)`. The same goes for endpoints the
  framework maps itself, such as health checks and SignalR hubs: map those outside the group.
- **The package doesn't enforce every API standard.** It accepts some requests the standards refuse,
  and its startup checks miss some mistakes.
  [Known limitations](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk.Resources/src/README.md#known-limitations)
  lists each.
