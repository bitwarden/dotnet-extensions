# Bitwarden.Server.Sdk.Data.Abstractions

**Audience:** engineers changing this package.

The owner a Bitwarden service narrows its restricted queries to. See [PACKAGE.md](PACKAGE.md) for how to use it.

## What belongs here

Only what a data layer and the packages that host it both need, so they agree without depending on each other. A data
layer narrows its queries through `IRowOwnership`, and Bitwarden.Server.Sdk.Service registers it with
`AddRowOwnership()`.

Nothing that touches the transport or the database: no `HttpContext`, no Entity Framework. Keep the dependencies to
Context (`DefaultRowOwnership` reads `IContext`), Errors (it refuses with `ForbiddenException`) and
Microsoft.Extensions.DependencyInjection.Abstractions (for `AddRowOwnership()`).

## How it works

`DefaultRowOwnership` is internal, and only `AddRowOwnership()` registers it, so a change to how the context is read
stays inside this package. It is registered with `TryAdd`, so a host's own `IRowOwnership` registered before it wins; a
service on Bitwarden.Server.Sdk.Service replaces it later from `ConfigureServices`, and the later registration wins.

A change must keep:

- **Refusal over widening.** An owner that is absent is refused, never read as "no restriction".

## Testing

Every type with logic has a test class of the same name in
`tests/Bitwarden.Server.Sdk.Data.Abstractions.Tests`.

```bash
dotnet test --project extensions/Bitwarden.Server.Sdk.Data.Abstractions/tests/Bitwarden.Server.Sdk.Data.Abstractions.Tests
```
