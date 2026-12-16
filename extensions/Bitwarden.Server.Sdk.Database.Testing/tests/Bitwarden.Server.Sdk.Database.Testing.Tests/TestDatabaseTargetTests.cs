using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Database.Testing.Tests;

public class TestDatabaseTargetTests
{
    private static readonly Func<DatabaseProvider, Task<string>> s_noProvisioning =
        _ => throw new InvalidOperationException("Unexpected provisioning.");

    [Fact]
    public async Task GetDatabaseAsync_ConfiguredConnectionString_IsUsedAsIs()
    {
        var target = Target(Configuration(("Databases:0:Type", "MySql"), ("Databases:0:ConnectionString", "Server=configured")), DatabaseProvider.MySql);

        var database = await target.GetDatabaseAsync();

        Assert.Equal(DatabaseProvider.MySql, database.Provider);
        Assert.Equal("Server=configured", database.ConnectionString);
    }

    [Fact]
    public async Task GetDatabaseAsync_NamedEntry_CarriesItsName()
    {
        var target = Assert.Single(TestDatabases.Get(
            Configuration(("Databases:0:Type", "MySql"), ("Databases:0:Name", "MariaDb"), ("Databases:0:ConnectionString", "Server=mariadb")),
            [DatabaseProvider.MySql],
            s_noProvisioning));

        var database = await target.GetDatabaseAsync();

        Assert.Equal("MariaDb", target.Name);
        Assert.Equal("MariaDb", database.Name);
        Assert.Equal(DatabaseProvider.MySql, database.Provider);
    }

    [Fact]
    public async Task GetDatabaseAsync_NoConnectionString_IsProvisioned()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "PostgreSql")),
            DatabaseProvider.PostgreSql,
            provider => Task.FromResult($"Host={provider}"));

        var database = await target.GetDatabaseAsync();

        Assert.Equal("Host=PostgreSql", database.ConnectionString);
    }

    [Fact]
    public async Task GetDatabaseAsync_Skipped_Throws()
    {
        var target = Target(Configuration(), DatabaseProvider.SqlServer);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => target.GetDatabaseAsync());
        Assert.Equal("SqlServer is not configured", exception.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => target.CreateServicesAsync(_ => { }));
    }

    [Fact]
    public async Task CreateServicesAsync_PointsEverySchemaAtTheDatabase()
    {
        var connectionString = $"Data Source={Guid.NewGuid()}";
        var target = Target(
            Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", connectionString)),
            DatabaseProvider.Sqlite);

        await using var services = await target.CreateServicesAsync(_ => { });

        var database = services.GetRequiredService<TestDatabase>();
        Assert.Equal(DatabaseProvider.Sqlite, database.Provider);
        Assert.Equal(connectionString, database.ConnectionString);

        var options = services.GetRequiredService<IOptionsMonitor<DatabaseOptions>>().Get("AnySchema");
        Assert.Equal(DatabaseProvider.Sqlite, options.Provider);
        Assert.Equal(connectionString, options.ConnectionString);
    }

    [Fact]
    public async Task CreateServicesAsync_PassesTheDatabaseToConfigureServices()
    {
        var configuration = Configuration(("Databases:0:Type", "SqlServer"), ("Databases:0:ConnectionString", "Server=configured"));
        DatabaseTestContext? context = null;

        await using var services = await Target(configuration, DatabaseProvider.SqlServer).CreateServicesAsync(c => context = c);

        Assert.NotNull(context);
        Assert.Equal(DatabaseProvider.SqlServer, context.Database.Provider);
        Assert.Equal("Server=configured", context.Database.ConnectionString);
        Assert.Same(configuration, context.Configuration);
        Assert.Same(configuration, services.GetRequiredService<IConfiguration>());
    }

    [Fact]
    public async Task CreateServicesAsync_WithTServices_RunsItsConfigureServices()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:")),
            DatabaseProvider.Sqlite);

        await using var services = await target.CreateServicesAsync<MarkerServices>();

        Assert.NotNull(services.GetService<Marker>());
    }

    [Fact]
    public async Task CreateServicesAsync_ConfiguredDatabase_IsNotMigrated()
    {
        var migrations = new MigrationCounter();
        var target = Target(
            Configuration(("Databases:0:Type", "PostgreSql"), ("Databases:0:ConnectionString", $"Host={Guid.NewGuid()}")),
            DatabaseProvider.PostgreSql);

        await using var services = await target.CreateServicesAsync(c => AddMigrator(c.Services, "Orders", migrations));

        Assert.Equal(0, migrations.Count);
    }

    [Fact]
    public async Task CreateServicesAsync_ProvisionedDatabase_MigratesEachSchemaOnce()
    {
        var connectionString = $"Host={Guid.NewGuid()}";
        var target = Target(
            Configuration(("Databases:0:Type", "PostgreSql")),
            DatabaseProvider.PostgreSql,
            _ => Task.FromResult(connectionString));
        var orders = new MigrationCounter();
        var invoices = new MigrationCounter();
        void Configure(DatabaseTestContext context)
        {
            AddMigrator(context.Services, "Orders", orders);
            AddMigrator(context.Services, "Invoices", invoices);
        }

        await using (await target.CreateServicesAsync(Configure))
        {
        }

        await using (await target.CreateServicesAsync(Configure))
        {
        }

        Assert.Equal(1, orders.Count);
        Assert.Equal(1, invoices.Count);
    }

    [Fact]
    public async Task CreateServicesAsync_CreatedDatabaseWithNoMigrator_Throws()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "PostgreSql")),
            DatabaseProvider.PostgreSql,
            _ => Task.FromResult($"Host={Guid.NewGuid()}"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => target.CreateServicesAsync(_ => { }));

        Assert.Equal(
            "The PostgreSql database was created for these tests, so it starts empty, but nothing is registered to " +
            "migrate it. Register a keyed IDatabaseMigrator for each schema, as Add{Schema}() does, or configure a " +
            "ConnectionString for a database that's already migrated.",
            exception.Message);
    }

    [Fact]
    public async Task CreateServicesAsync_IsolatedWithNoMigrator_Throws()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:")),
            DatabaseProvider.Sqlite);

        await Assert.ThrowsAsync<InvalidOperationException>(() => target.CreateServicesAsync(_ => { }, isolated: true));
    }

    [Fact]
    public async Task CreateServicesAsync_ConfiguredDatabaseWithNoMigrator_IsFine()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:")),
            DatabaseProvider.Sqlite);

        await using var services = await target.CreateServicesAsync(_ => { });

        Assert.NotNull(services.GetRequiredService<TestDatabase>());
    }

    [Fact]
    public async Task CreateServicesAsync_Isolated_DropsTheTestDatabaseWithoutADbContext()
    {
        // Code that reads TestDatabase directly, with its own migrator and no DbContext.
        var target = Target(
            Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:")),
            DatabaseProvider.Sqlite);

        string path;
        await using (var services = await target.CreateServicesAsync(
            c => c.Services.AddKeyedScoped<IDatabaseMigrator>("Direct", (sp, _) => new SqliteFileMigrator(sp.GetRequiredService<TestDatabase>())),
            isolated: true))
        {
            path = new SqliteConnectionStringBuilder(services.GetRequiredService<TestDatabase>().ConnectionString).DataSource;
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), "bwtest_"), path);
            Assert.True(File.Exists(path));
        }

        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task CreateServicesAsync_Isolated_MigrationFails_ReportsTheMigrationFailure()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:")),
            DatabaseProvider.Sqlite);

        // The context can't be constructed, so cleanup fails as well as the migration.
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => target.CreateServicesAsync(
            c =>
            {
                c.Services.AddDbContext<ShopContext>(_ => throw new InvalidOperationException("cleanup"));
                c.Services.AddKeyedScoped<IDatabaseMigrator>("Shop", (sp, _) =>
                {
                    // Hands out the isolated database, so cleanup has something to drop.
                    _ = sp.GetRequiredService<IOptionsMonitor<DatabaseOptions>>().Get("Shop");
                    throw new InvalidOperationException("migration");
                });
            },
            isolated: true));

        Assert.Equal("migration", exception.Message);
    }

    [Fact]
    public async Task CreateServicesAsync_MigrationFails_Throws()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "MySql")),
            DatabaseProvider.MySql,
            _ => Task.FromResult($"Server={Guid.NewGuid()}"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => target.CreateServicesAsync(c =>
            c.Services.AddKeyedScoped<IDatabaseMigrator>("Orders", (_, _) => throw new InvalidOperationException("broken"))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateServicesAsync_MigratesOneSchemaAtATime(bool isolated)
    {
        var target = Target(
            Configuration(("Databases:0:Type", "PostgreSql")),
            DatabaseProvider.PostgreSql,
            _ => Task.FromResult($"Host={Guid.NewGuid()}"));
        var tracker = new ConcurrencyTracker();

        await using var services = await target.CreateServicesAsync(
            c =>
            {
                foreach (var name in (string[])["Orders", "Invoices", "Customers"])
                {
                    c.Services.AddKeyedScoped<IDatabaseMigrator>(name, (_, _) => new SlowMigrator(name, tracker));
                }
            },
            isolated);

        Assert.Equal(3, tracker.Completed);
        Assert.Equal(1, tracker.MostAtOnce);
    }

    [Fact]
    public async Task CreateServicesAsync_Isolated_MigratesNewDatabasesEveryTime()
    {
        // Configured, so shared services would never migrate it.
        var target = Target(
            Configuration(("Databases:0:Type", "PostgreSql"), ("Databases:0:ConnectionString", "Host=configured;Database=shared")),
            DatabaseProvider.PostgreSql);
        var migrations = new MigrationCounter();

        await using var first = await target.CreateServicesAsync(c => AddMigrator(c.Services, "Orders", migrations), isolated: true);
        await using var second = await target.CreateServicesAsync(c => AddMigrator(c.Services, "Orders", migrations), isolated: true);

        Assert.Equal(2, migrations.Count);
        var firstOptions = first.GetRequiredService<IOptionsMonitor<DatabaseOptions>>().Get("Orders");
        var secondOptions = second.GetRequiredService<IOptionsMonitor<DatabaseOptions>>().Get("Orders");
        Assert.Contains("host=configured", firstOptions.ConnectionString, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("database=bwtest_orders_", firstOptions.ConnectionString, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(firstOptions.ConnectionString, secondOptions.ConnectionString);
        // TestDatabase is isolated too, on the same server, for code that builds connections from it.
        var firstDatabase = first.GetRequiredService<TestDatabase>().ConnectionString;
        Assert.Matches("(?i)^host=configured;database=bwtest_[0-9a-f]{12}$", firstDatabase);
        Assert.NotEqual(firstDatabase, second.GetRequiredService<TestDatabase>().ConnectionString);
    }

    [Fact]
    public async Task CreateServicesAsync_Isolated_RegistrationsCanStillOverrideASchema()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:")),
            DatabaseProvider.Sqlite);

        await using var services = await target.CreateServicesAsync(
            c =>
            {
                AddMigrator(c.Services, "Orders", new MigrationCounter());
                c.Services.Configure<DatabaseOptions>("Pinned", o => o.ConnectionString = "Data Source=pinned.db");
            },
            isolated: true);

        Assert.Equal("Data Source=pinned.db", services.GetRequiredService<IOptionsMonitor<DatabaseOptions>>().Get("Pinned").ConnectionString);
    }

    [Fact]
    public async Task CreateServicesAsync_Isolated_DropsItsDatabasesOnDispose()
    {
        var target = Target(
            Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:")),
            DatabaseProvider.Sqlite);
        var pinned = Path.Combine(Path.GetTempPath(), $"pinned-{Guid.NewGuid():N}.db");

        string isolated;
        await using (var services = await target.CreateServicesAsync(
            c =>
            {
                AddShop<ShopContext>(c.Services, "Shop");
                AddShop<PinnedShopContext>(c.Services, "Pinned");
                c.Services.Configure<DatabaseOptions>("Pinned", o => o.ConnectionString = $"Data Source={pinned}");
            },
            isolated: true))
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ShopContext>();
            db.Orders.Add(new Order { Id = Guid.NewGuid() });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);

            isolated = new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), "bwtest_shop_"), isolated);
            Assert.True(File.Exists(isolated));
            Assert.True(File.Exists(pinned));
        }

        Assert.False(File.Exists(isolated));
        // Pointed elsewhere by a registration, so not created for these services.
        Assert.True(File.Exists(pinned));
        File.Delete(pinned);
    }

    private static void AddShop<TContext>(IServiceCollection services, string name)
        where TContext : ShopContext
    {
        services.AddDbContext<TContext>((sp, options) =>
            options.UseSqlite(sp.GetRequiredService<IOptionsMonitor<DatabaseOptions>>().Get(name).ConnectionString));
        services.AddKeyedScoped<IDatabaseMigrator>(name, (sp, _) => new EnsureCreatedMigrator(name, sp.GetRequiredService<TContext>()));
    }

    private static TestDatabaseTarget Target(
        IConfiguration configuration,
        DatabaseProvider provider,
        Func<DatabaseProvider, Task<string>>? provision = null)
        => Assert.Single(TestDatabases.Get(configuration, [provider], provision ?? s_noProvisioning));

    private static IConfiguration Configuration(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value)))
            .Build();

    private static void AddMigrator(IServiceCollection services, string name, MigrationCounter counter)
        => services.AddKeyedScoped<IDatabaseMigrator>(name, (_, _) => new CountingMigrator(name, counter));

    private sealed class Marker
    {
    }

    public class ShopContext : DbContext
    {
        public ShopContext(DbContextOptions<ShopContext> options)
            : base(options)
        {
        }

        protected ShopContext(DbContextOptions options)
            : base(options)
        {
        }

        public DbSet<Order> Orders => Set<Order>();
    }

    public sealed class PinnedShopContext : ShopContext
    {
        public PinnedShopContext(DbContextOptions<PinnedShopContext> options)
            : base(options)
        {
        }
    }

    public sealed class Order
    {
        public Guid Id { get; set; }
    }

    private sealed class EnsureCreatedMigrator : IDatabaseMigrator
    {
        private readonly DbContext _context;

        public EnsureCreatedMigrator(string name, DbContext context)
        {
            Name = name;
            _context = context;
        }

        public string Name { get; }

        public Task MigrateAsync(CancellationToken cancellationToken = default)
            => _context.Database.EnsureCreatedAsync(cancellationToken);
    }

    private sealed class MarkerServices : IDatabaseTestServices
    {
        public static void ConfigureServices(DatabaseTestContext context) => context.Services.AddSingleton<Marker>();
    }

    private sealed class SqliteFileMigrator : IDatabaseMigrator
    {
        private readonly TestDatabase _database;

        public SqliteFileMigrator(TestDatabase database)
        {
            _database = database;
        }

        public string Name => "Direct";

        public async Task MigrateAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = new SqliteConnection(_database.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Orders (Id TEXT PRIMARY KEY)";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private sealed class ConcurrencyTracker
    {
        private int _running;
        private int _mostAtOnce;
        private int _completed;

        public int MostAtOnce => _mostAtOnce;

        public int Completed => _completed;

        public void Start()
        {
            var running = Interlocked.Increment(ref _running);
            int most;
            while (running > (most = _mostAtOnce) && Interlocked.CompareExchange(ref _mostAtOnce, running, most) != most)
            {
            }
        }

        public void Stop()
        {
            Interlocked.Decrement(ref _running);
            Interlocked.Increment(ref _completed);
        }
    }

    private sealed class SlowMigrator : IDatabaseMigrator
    {
        private readonly ConcurrencyTracker _tracker;

        public SlowMigrator(string name, ConcurrencyTracker tracker)
        {
            Name = name;
            _tracker = tracker;
        }

        public string Name { get; }

        public async Task MigrateAsync(CancellationToken cancellationToken = default)
        {
            _tracker.Start();
            await Task.Delay(50, cancellationToken);
            _tracker.Stop();
        }
    }

    private sealed class MigrationCounter
    {
        private int _count;

        public int Count => _count;

        public void Increment() => Interlocked.Increment(ref _count);
    }

    private sealed class CountingMigrator : IDatabaseMigrator
    {
        private readonly MigrationCounter _counter;

        public CountingMigrator(string name, MigrationCounter counter)
        {
            Name = name;
            _counter = counter;
        }

        public string Name { get; }

        public Task MigrateAsync(CancellationToken cancellationToken = default)
        {
            _counter.Increment();
            return Task.CompletedTask;
        }
    }
}
