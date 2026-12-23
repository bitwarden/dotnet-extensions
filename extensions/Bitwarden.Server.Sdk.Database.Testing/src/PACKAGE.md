# Bitwarden.Server.Sdk.Database.Testing

## About

Test helpers for database schemas built with `Bitwarden.Server.Sdk.Database`:

- `[DatabaseData<TServices>]` runs an xUnit v3 theory once per database provider, resolving the test's
  parameters from services registered against that provider's database. The helpers behind it,
  `TestDatabases` and `TestDatabaseTarget`, work with any test framework.
- Support for **migration test snippets**: two small programs, one built from the code before a
  change and one from the code after it, run around the change's migrations to show that data written
  by the old code survives them. The `migration-tester` tool
  (`Bitwarden.Server.Sdk.Database.Testing.Tool`) builds and runs them.

Both read the databases to use from the same configuration.

## Configuring databases

List the databases under `Databases`:

```json
{
  "Databases": [
    { "Type": "SqlServer", "ConnectionString": "Server=localhost;User Id=sa;Password=…;TrustServerCertificate=true" },
    { "Type": "PostgreSql" },
    { "Type": "MySql", "ConnectionString": "Server=localhost;Uid=root;Pwd=…" },
    { "Type": "MySql", "Name": "MariaDb", "ConnectionString": "Server=localhost;Port=4306;Uid=root;Pwd=…" },
    { "Type": "Sqlite", "Enabled": false }
  ]
}
```

| Key | Default | Description |
|-----|---------|-------------|
| `Type` | *(required)* | `SqlServer`, `PostgreSql` (or `Postgres`), `MySql` or `Sqlite` |
| `Name` | the `Type` | Labels the entry's test rows. Needed to list a provider more than once, such as MySQL and MariaDB |
| `ConnectionString` | *(none)* | The database to use. Leave it out to have one created for you |
| `Enabled` | `true` | `false` skips the entry without removing it |

A provider with no `ConnectionString` gets a database of its own: a container for SQL Server,
PostgreSQL and MySQL, which needs Docker, and a temporary file for SQLite. It is created the first time
something needs it, and shared for the rest of the process. A provider that isn't listed is skipped.

The connection string of a created database always names a database: `bwtest` for SQL Server, which is
created in the container, and the image's own default for PostgreSQL (`postgres`) and MySQL (`test`).

A provider may be listed more than once if each of its entries has a distinct `Name`. Names are compared
without regard to case, and two entries sharing one is an error, as is naming an entry after another
provider, which still gets a row of its own when it has no entry. Only one of a provider's enabled entries may
leave out its `ConnectionString`, because the database created for it is shared by the whole provider.

## Running tests against every database

```csharp
using Bitwarden.Server.Sdk.Database.Testing;

public class OrderRepositoryTests
{
    [Theory]
    [DatabaseData<OrderTestServices>]
    public async Task CreateAsync_StoresTheOrder(IOrderRepository orders, TestDatabase database)
    {
        // Runs once per configured provider; database.Provider says which.
    }

    [Theory]
    [DatabaseData<OrderTestServices>(Isolated = true)]
    public async Task Purge_DeletesEveryOrder(IOrderRepository orders)
    {
        // Runs against databases of its own; see Isolated databases below.
    }
}

internal sealed class OrderTestServices : IDatabaseTestServices
{
    public static void ConfigureServices(DatabaseTestContext context)
    {
        context.Services.AddOrderDatabase();
        context.Services.AddScoped<IOrderRepository, OrderRepository>();
    }
}
```

### Naming the attribute once

Most test projects use the same `IDatabaseTestServices` everywhere, so give the closed attribute a name
in a global using rather than repeating the type argument on every test:

```csharp
// GlobalUsings.cs
global using DatabaseData = Bitwarden.Server.Sdk.Database.Testing.DatabaseDataAttribute<Acme.Orders.Tests.OrderTestServices>;
```

```csharp
[Theory]
[DatabaseData]
public async Task CreateAsync_StoresTheOrder(IOrderRepository orders) { ... }

[Theory]
[DatabaseData(Isolated = true)]
public async Task Purge_DeletesEveryOrder(IOrderRepository orders) { ... }
```

The same alias can go in the test project file instead, with the angle brackets escaped:

```xml
<ItemGroup>
  <Using Include="Bitwarden.Server.Sdk.Database.Testing.DatabaseDataAttribute&lt;Acme.Orders.Tests.OrderTestServices&gt;" Alias="DatabaseData" />
</ItemGroup>
```

A project with more than one services type can give each its own alias, such as `OrderDatabaseData` and
`InvoiceDatabaseData`.

### What each row gets

Each entry gives a row labelled with its `Name`, which a test reads from `TestDatabase.Name`. A provider
that isn't configured gives one skipped row, and a disabled entry a skipped row, each saying so. An entry
whose services can't be built, because its container won't start, a
migration fails, or `ConfigureServices` throws, fails its own row with that error; the other rows still
run.

Every parameter is resolved from the row's services, inside a scope that lasts as long as the test, so
scoped services such as a `DbContext` can be parameters. Before `ConfigureServices` runs, the services
already hold:

- `DatabaseOptions` for **every** name, pointing at the row's database, so `Add{Schema}()` needs no
  configuration of its own
- the row's `TestDatabase`
- the test `IConfiguration`
- logging with no providers. To see log output, add a provider in `ConfigureServices` that writes to
  `TestContext.Current.TestOutputHelper`.

Rows are built when the theory runs, not during discovery, because building one may start a container.

### Isolated databases

By default every test in the process shares each entry's database, so tests see each other's data
and must not assume empty tables. Set `Isolated = true` on the attribute, or pass `isolated: true` to `CreateServicesAsync`, to give
a test databases of its own instead:

- Each schema gets a new database named after it, such as `bwtest_order_3f2a9c1b7e04`, on the target's
  server. That's the shared container when the database was created for you, or the configured server
  otherwise, which then needs permission to create databases. SQLite gets a new temporary file.
- Every schema registered is migrated into its new database before `CreateServicesAsync` returns, every
  time, so isolation costs one migration per schema per row.
- `TestDatabase` is isolated too: it names a database of its own on the same server, such as
  `bwtest_3f2a9c1b7e04`, for code that builds its connections from it rather than from
  `DatabaseOptions`. Something registered still has to create and migrate it; see
  [Migrations](#migrations).
- The databases are dropped when the services are disposed, which for the attribute is when the theory
  finishes. Each schema's `DbContext` drops its own, and SQL Server databases and SQLite files are
  dropped directly as well. A PostgreSQL or MySQL database no `DbContext` connects to is left behind:
  harmless in a container, which goes when the run ends, but it stays on a configured server. A database
  a registration points somewhere else is never dropped.

Isolated and shared tests can be mixed freely; they never touch each other's databases.

### Other test frameworks

The attribute is a loop over two helpers, which you can use directly. `TestDatabases.Get` returns a
`TestDatabaseTarget` per entry, plus a skipped one for each provider with no entry. One with a `SkipReason` is one the tests shouldn't run against; for
any other, `CreateServicesAsync` builds the same services the attribute's rows get:

```csharp
var configuration = TestDatabases.LoadConfiguration(typeof(OrderRepositoryTests).Assembly);

foreach (var target in TestDatabases.Get(configuration))
{
    if (target.SkipReason is not null)
        continue;

    await using var services = await target.CreateServicesAsync<OrderTestServices>(isolated: false);
    // Resolve what the test needs from services.
}
```

`Get` takes the providers to return targets for, in order; by default it returns all of them. There's
also an overload of `CreateServicesAsync` that takes an `Action<DatabaseTestContext>`, and
`GetDatabaseAsync` gives just the `TestDatabase`, creating it if needed, when you don't want services.

### Where configuration comes from

1. The test project's user secrets, so set a `UserSecretsId` in the test project to use them
2. Environment variables prefixed with `BW_TEST_`, such as `BW_TEST_Databases__0__Type=PostgreSql`

`LoadConfiguration` builds this once per assembly. `Get` takes any `IConfiguration` that has a
`Databases` section, so you can bring your own configuration.

### Migrations

A database created for you starts empty, so `CreateServicesAsync` migrates every schema registered in
`ConfigureServices`, found through its keyed `IDatabaseMigrator`, before it returns. That happens once per
database for the whole run. A database you configure with a
connection string is used as it is and never migrated, because preparing it belongs to whoever owns it.

A created database with nothing registered to migrate it fails, saying so, rather than letting the tests
run against empty tables. A configured database needs no migrator.

In a shared created database, schemas migrated with EF Core share its migrations history table. When
more than one schema needs testing, isolate those tests, give each schema its own test project, or
configure a connection string per schema. Isolated databases don't have this problem, because each schema gets a
database of its own.

### Without `Bitwarden.Server.Sdk.Database`

A team whose schema isn't built with `Bitwarden.Server.Sdk.Database` can still use all of this. Build its
registrations from `context.Database`, the provider and connection string, instead of `DatabaseOptions`:

```csharp
internal sealed class VaultTestServices : IDatabaseTestServices
{
    public static void ConfigureServices(DatabaseTestContext context)
    {
        context.Services.AddVaultRepositories(context.Database.Provider, context.Database.ConnectionString);

        // Only needed for databases created for the tests, including isolated ones.
        context.Services.AddKeyedScoped<IDatabaseMigrator>("Vault", (sp, _) =>
            new VaultMigrator(sp.GetRequiredService<TestDatabase>()));
    }
}

internal sealed class VaultMigrator : IDatabaseMigrator
{
    private readonly TestDatabase _database;

    public VaultMigrator(TestDatabase database) => _database = database;

    public string Name => "Vault";

    // Create the database if it doesn't exist, then apply the schema with whatever migrates it today.
    public Task MigrateAsync(CancellationToken cancellationToken = default)
        => ExistingMigrations.ApplyAsync(_database.ConnectionString, cancellationToken);
}
```

`IDatabaseMigrator` is the hook for any migration tool: the package only calls `MigrateAsync`. Register
the same migrator in migration test snippets, whose `Create` migrates through it. Against
databases that are already migrated, configured with connection strings, no migrator is needed at all.

## Migration test snippets

A snippet is a C# file-based program that references this package. The **base** snippet runs first,
built from the code before the change: its `Create` migrates the database with that code, then it writes
data and records what it wrote in `Output`. The **head** snippet runs next, built from the code after the
change: its `Create` applies the change's migrations, then it reads what base wrote from `Input` and
checks the data survived.

```mermaid
sequenceDiagram
    participant Base as Base snippet (code before the change)
    participant Db as Test database
    participant Head as Head snippet (code after the change)

    Base->>Db: Create migrates with the code before the change
    Base->>Db: Write data
    Base-->>Head: Output becomes Input
    Head->>Db: Create applies the change's migrations
    Head->>Db: Check the data survived
```

```csharp
#:package Bitwarden.Server.Sdk.Database.Testing@0.1.0-alpha.1
#:project src/OrderDatabase/OrderDatabase.csproj

var context = Create(services => services.AddOrderDatabase());

await using var scope = context.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrderDatabaseContext>();
var order = new Order { Total = 42 };
db.Orders.Add(order);
await db.SaveChangesAsync();

context.Output["orderId"] = order.Id;
```

```csharp
#:package Bitwarden.Server.Sdk.Database.Testing@0.1.0-alpha.1
#:project src/OrderDatabase/OrderDatabase.csproj

var context = Create(services => services.AddOrderDatabase());

var orderId = context.Input["orderId"]!.GetValue<Guid>();
await using var scope = context.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrderDatabaseContext>();
var order = await db.Orders.FindAsync(orderId);

Console.WriteLine($"Total: {order?.Total}");
```

`#:project` paths are relative to the snippet, which the tool places at the root of each side's checkout. Use the
same version of this package as the tool, which `setup`'s stubs already do.

In a repository using central package management, a `#:package` directive can't carry a version. Leave it
off, as `#:package Bitwarden.Server.Sdk.Database.Testing`, and pin the version with a `PackageVersion`
item in `Directory.Packages.props`, as for any other package. The tool's `setup` writes stubs that way
when the repository root has a `Directory.Packages.props`.

### `Create(Action<IServiceCollection> configureServices)`

Builds the snippet's services and returns the context for its side. The services hold `IConfiguration`,
logging with no providers, and, when the tool names a database, its `TestDatabase` and `DatabaseOptions`
for every name pointing at it.

When the tool names a database, `Create` then migrates every schema registered in `configureServices`,
found through its keyed `IDatabaseMigrator`, before it returns. `Add{Schema}()` registers one. A team not on
`Bitwarden.Server.Sdk.Database` registers its own, as for tests (see [Without
`Bitwarden.Server.Sdk.Database`](#without-bitwardenserversdkdatabase)). With nothing registered to migrate
it, `Create` fails rather than let base write into an empty database. A migration that fails shows as that
snippet failing, with the migrator's error.

- **Base** returns a `BaseContext`. When the program exits normally, `Output` is written as JSON to the
  file the tool names in `BW_MIGRATION_TEST_DATA`.
- **Head** reads that file, then returns a `HeadContext` holding it as `Input`.

Both snippets can write to the console freely: the tool shows each one's output in its comment, and
data only passes between them through the file.

| Member | Type | Description |
|--------|------|-------------|
| `BaseContext.Services` | `IServiceProvider` | The snippet's services |
| `BaseContext.Output` | `JsonObject` | Data to pass to the head snippet |
| `HeadContext.Services` | `IServiceProvider` | The snippet's services |
| `HeadContext.Input` | `JsonObject` | Data written by the base snippet |

### Configuration

`IConfiguration` is loaded from an optional `config.json` in the tool's working directory, the folder
holding both checkouts, then from environment variables. The same `config.json` holds the `Databases`
section the tool picks a database from.

### Building outside the tool

The tool sets the `BitMigrationTestSide` property to `base` or `head` to choose which `Create` is compiled
in. To build a snippet by hand, set it yourself:

```bash
dotnet build _migration_tester.cs -p:BitMigrationTestSide=base
```

To run one by hand, name the data file too: base writes it and head reads it.

```bash
BW_MIGRATION_TEST_DATA=/tmp/data.json dotnet run --no-build _migration_tester.cs
```

The property also turns off `PublishAot`, which file-based programs default on and which stops EF Core
building its model. Test projects referencing the package for `[DatabaseData]` never set it, so the
package changes nothing in them.
