using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations.Schema;
using Bitwarden.Server.Sdk.Database;
using Bitwarden.Server.Sdk.Database.Testing;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(Bitwarden.Server.Sdk.Resources.IntegrationTests.Querying.GadgetDatabases))]

namespace Bitwarden.Server.Sdk.Resources.IntegrationTests.Querying;

public sealed class GadgetDatabases : IAsyncDisposable
{
    // Listed here because a provider missing from the machine's own configuration is skipped.
    private static readonly IConfiguration Configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(Enum.GetNames<DatabaseProvider>()
            .Select((provider, index) => KeyValuePair.Create($"Databases:{index}:Type", (string?)provider)))
        .Build();

    private readonly ConcurrentDictionary<DatabaseProvider, Lazy<Task<ServiceProvider>>> _services = new();

    public async Task<GadgetContext> ContextAsync(DatabaseProvider provider)
    {
        var services = await _services.GetOrAdd(
            provider,
            each => new(() => TestDatabases.Get(Configuration, [each]).Single().CreateServicesAsync(Register))).Value;

        return new GadgetContext(services.GetRequiredService<DbContextOptions<GadgetContext>>());
    }

    public async ValueTask DisposeAsync()
    {
        // One that failed to start has already failed every test that needed it.
        foreach (var services in _services.Values.Select(each => each.Value).Where(each => each.IsCompletedSuccessfully))
        {
            await (await services).DisposeAsync();
        }
    }

    private static void Register(DatabaseTestContext test)
    {
        var connection = test.Database.ConnectionString;

        test.Services.AddDbContext<GadgetContext>(
            options => _ = test.Database.Provider switch
            {
                DatabaseProvider.MySql => options.UseMySql(connection, ServerVersion.AutoDetect(connection)),
                DatabaseProvider.PostgreSql => options.UseNpgsql(connection),
                DatabaseProvider.Sqlite => options.UseSqlite(connection),
                DatabaseProvider.SqlServer => options.UseSqlServer(connection),
                _ => throw new ArgumentOutOfRangeException(nameof(test), test.Database.Provider, null),
            });
        test.Services.AddKeyedScoped<IDatabaseMigrator, GadgetMigrator>(GadgetMigrator.Schema);
    }

    private sealed class GadgetMigrator(GadgetContext context) : IDatabaseMigrator
    {
        public const string Schema = "Gadgets";

        public string Name => Schema;

        public async Task MigrateAsync(CancellationToken cancellationToken = default)
        {
            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.AddRange(GadgetRow.All);
            await context.SaveChangesAsync(cancellationToken);
        }
    }
}

public sealed class GadgetContext(DbContextOptions<GadgetContext> options) : DbContext(options)
{
    public DbSet<GadgetRow> Gadgets => Set<GadgetRow>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configuration)
    {
        // Entity Framework stores a DateTimeOffset as text in SQLite, and refuses to compare or order by it.
        if (Database.IsSqlite())
        {
            configuration.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        }
    }
}

public sealed class GadgetRow
{
    public static readonly GadgetRow[] All =
    [
        new()
        {
            Id = 1,
            Name = "bolt",
            Count = 1,
            Score = null,
            Active = true,
            Shade = Shade.Light,
            OwnerId = new Guid("11111111-1111-1111-1111-111111111111"),
            Seen = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Stored = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        },
        new()
        {
            Id = 2,
            Name = "nut",
            Count = 2,
            Score = 5,
            Active = false,
            Shade = Shade.DarkBlue,
            OwnerId = new Guid("22222222-2222-2222-2222-222222222222"),
            Seen = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
            Stored = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
        },
        new()
        {
            Id = 3,
            Name = "bolt_10%",
            Count = 3,
            Score = 7,
            Active = true,
            Shade = Shade.Light,
            OwnerId = new Guid("33333333-3333-3333-3333-333333333333"),
            Seen = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero),
            Stored = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
        },
    ];

    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int Count { get; set; }

    public int? Score { get; set; }

    public bool Active { get; set; }

    public Shade Shade { get; set; }

    public Guid OwnerId { get; set; }

    public DateTimeOffset Seen { get; set; }

    public DateTime Stored { get; set; }
}

public enum Shade
{
    Light,
    DarkBlue,
}

public sealed record Gadget : Resource
{
    [Filterable]
    [Sortable(Default = true)]
    public string? Name { get; init; }

    [Filterable]
    [Sortable]
    public int Count { get; init; }

    [Filterable]
    public int? Score { get; init; }

    [Filterable]
    [Sortable]
    public bool Active { get; init; }

    [Filterable]
    [Sortable]
    public Shade Shade { get; init; }

    [Filterable(MappedTo = nameof(GadgetRow.OwnerId))]
    [Sortable(MappedTo = nameof(GadgetRow.OwnerId))]
    public Guid Owner { get; init; }

    [Filterable]
    [Sortable]
    public DateTimeOffset Seen { get; init; }

    [Filterable]
    [Sortable]
    public DateTime Stored { get; init; }
}
