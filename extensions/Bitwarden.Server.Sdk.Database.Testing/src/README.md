# Bitwarden.Server.Sdk.Database.Testing

Developer notes. Consumer documentation is in [PACKAGE.md](PACKAGE.md).

## Snippet build targets

Snippets reference the package with `#:package`, so NuGet imports
`build/Bitwarden.Server.Sdk.Database.Testing.targets` and restores the dependencies like any package
reference. Those targets are imported into *every* project referencing the package, test projects
included, so everything in them is conditioned on `BitMigrationTestSide`, which only the migration tester
(or someone building a snippet by hand) sets.

When it is set, they compile in the matching `Create` helper from `Content/`, which is packed as source
rather than compiled into this library, and turn `PublishAot` off. File-based
programs default it on, which disables dynamic code even under `dotnet run`, so EF Core throws as soon as
it builds a model. The trim and AOT analyzers have already been switched on from `PublishAot` by the time
the targets load, so they're turned off too. Otherwise their warnings would fail snippets built in a
repository that treats warnings as errors.

## The attribute and the helpers

`DatabaseDataAttribute` is deliberately thin: a loop over `TestDatabases.Get` that turns each
`TestDatabaseTarget` into an xUnit row. Everything it relies on is public, so other test frameworks can
build the same thing, and PACKAGE.md shows how. Keep behaviour in the helpers, not the attribute.

The package references `xunit.v3.extensibility.core` for the attribute, so snippets and the
`migration-tester` tool carry it too.

A provider that fails to build doesn't throw out of `GetData`, because xUnit then fails the whole
theory as one test and the other providers' rows never run. Instead the row gets placeholder arguments
and a `DatabaseDataFailure` trait keyed to the saved error. The attribute is also an
`IBeforeAfterTestAttribute`, and its `Before` rethrows that error, with its original stack trace, for that
row alone, before the test method is called.

`GetData` runs when the theory executes, not during discovery (`SupportsDiscoveryEnumeration` returns
`false`): a row may start a container and migrate it, and holds live services that couldn't be serialized
into a discovered test case anyway.

## Created databases

A created SQL Server database is `bwtest`, created in the container straight after it starts, so its
connection string never leaves someone in `master`. PostgreSQL and MySQL containers already name a
default database. MySQL containers run as root, because the image grants its other user only its own
database, and isolated tests create more.

`CreateServicesAsync` refuses a created or isolated database with no keyed `IDatabaseMigrator`
registered: it would be empty, and the tests would fail on missing tables with no hint why. xUnit has
nowhere a warning would be seen, so it's an error, which the attribute turns into a failure of that
provider's row.

## Isolated databases

`IsolatedDatabases` is registered as an `IConfigureNamedOptions<DatabaseOptions>` and hands each options
name a database of its own on the target's server. It also makes the isolated `TestDatabase`, a further
database on that server, for code that builds its connections from `TestDatabase`. It only rewrites
connection strings: the registered migrators create the databases (DbUp and EF Core both create a
missing one).

Dropping happens in `IsolatedDatabaseCleanup.DisposeAsync`. It's resolved straight after the services
are built, so the container disposes it last. Each registered `DbContext` drops its own database through
`EnsureDeletedAsync`; by then the container can't resolve anything, so the contexts come from a copy built
from the same registrations. SQL Server databases are then dropped directly through SqlClient, which the
package already has through `Bitwarden.Server.Sdk.Database`, and SQLite files deleted, because code
reading `TestDatabase` often has no `DbContext`. PostgreSQL and MySQL have no driver here, so one without
a context stays until its container goes. A failure to drop is reported, but never in place of a migration
failure from `CreateServicesAsync`.

## Testing

```bash
dotnet run --project ../tests/Bitwarden.Server.Sdk.Database.Testing.Tests
```

The tests go through an internal `TestDatabases.Get` overload that takes a stub provisioner, and the
attribute's internal `GetDataAsync`, which takes targets, with in-memory configuration, so they need
neither Docker nor environment variables.
