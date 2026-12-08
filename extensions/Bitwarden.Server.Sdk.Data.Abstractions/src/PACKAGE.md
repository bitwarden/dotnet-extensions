# Bitwarden.Server.Sdk.Data.Abstractions

**Audience:** engineers writing a Bitwarden service's data layer.

## About

The owner every restricted query is narrowed to (`IRowOwnership`), and the registration that reads it from the current
request (`AddRowOwnership()`). It references only Bitwarden.Server.Sdk.Context, Bitwarden.Server.Sdk.Errors and
Microsoft.Extensions.DependencyInjection.Abstractions, so a data layer can depend on it without depending on a database
or on the packages that host a service.

## Installing

```bash
dotnet add package Bitwarden.Server.Sdk.Data.Abstractions
```

## Key concepts

- **The owner comes from the request.** The `IRowOwnership` that `AddRowOwnership()` registers reads the owner from
  `IContext`, which Bitwarden.Server.Sdk.Authorization registers. Bitwarden.Server.Sdk.Service calls
  `AddRowOwnership()` for every service.
- **A service can supply its own.** Under Bitwarden.Server.Sdk.Service, a service whose rows are owned by something
  else registers its own `IRowOwnership` from its `ConfigureServices` with `Add*`, not `TryAdd*`: that runs after the
  default is registered, and the later registration wins. A host that calls `AddRowOwnership()` itself registers its own
  first instead, since `AddRowOwnership()` adds one only when none is registered.
- **Absent is refused, never widened.** A query that needs an owner the request doesn't name is refused, rather than
  read as "no restriction".

## Usage

### Register it

Bitwarden.Server.Sdk.Service does this for you. A host built without it registers it itself. `Program.cs`:

```csharp
builder.Services.AddRowOwnership();
```

### Narrow a query to its owner

Ask `IRowOwnership` for the owner, and filter by it. `SharedWidgetQueries.cs`:

```csharp
using Bitwarden.Server.Sdk.Data;

public sealed class SharedWidgetQueries(IRowOwnership ownership, IWidgetRows rows)
{
    public Task<IReadOnlyList<Widget>> ListAsync(CancellationToken cancellationToken) =>
        rows.ListAsync(ownership.RequireOrganization(), cancellationToken);

    // Rows a person or an organization may own: an absent organization is ordinary here.
    public Task<IReadOnlyList<Widget>> ListMineAsync(CancellationToken cancellationToken) =>
        ownership.Organization() is { } organization
            ? rows.ListAsync(organization, cancellationToken)
            : rows.ListForUserAsync(ownership.RequireUser(), cancellationToken);
}
```

`RequireOrganization()`, `RequireUser()` and `RequireProvider()` throw `ForbiddenException`, which a service answers
with `403`, when the request names no such owner. A missing header is refused rather than read as "no restriction".
Use them for rows that always have an owner of that kind, and the nullable `Organization()`, `User()` and `Provider()`
only for rows a person or an organization may own.

## Gotchas and constraints

- **The owner kinds are expected to become extensible.** Organization, user and provider are fixed today, as pairs of
  methods. A later version may name an owner by kind instead, so a new kind of owner doesn't change every layer. Expect
  `IRowOwnership`'s shape to change when it does.
- **The owner is the request's, not the row's.** `IRowOwnership` says who the request is about. Comparing it with the
  rows a query reads is the data layer's job.
