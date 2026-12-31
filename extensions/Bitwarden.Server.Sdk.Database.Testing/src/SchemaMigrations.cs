using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Finds the schemas registered in a set of services, through their keyed <see cref="IDatabaseMigrator"/>,
/// and migrates them. Shared by database tests and migration test snippets.
/// </summary>
internal static class SchemaMigrations
{
    /// <summary>
    /// The keys of the schemas registered in <paramref name="services"/>.
    /// </summary>
    public static IReadOnlyList<object> Keys(IServiceCollection services)
        => services
            .Where(d => d.IsKeyedService && d.ServiceType == typeof(IDatabaseMigrator) && d.ServiceKey is not null)
            .Select(d => d.ServiceKey!)
            .Distinct()
            .ToList();

    /// <summary>
    /// The error for a database created for tests with nothing registered to migrate it, which would
    /// otherwise surface later as missing tables.
    /// </summary>
    public static InvalidOperationException NothingToMigrateForTests(DatabaseProvider provider)
        => new(
            $"The {provider} database was created for these tests, so it starts empty, but nothing is registered to " +
            $"migrate it. Register a keyed {nameof(IDatabaseMigrator)} for each schema, as Add{{Schema}}() does, or " +
            "configure a ConnectionString for a database that's already migrated.");

    /// <summary>
    /// The error for a migration test snippet with nothing registered to migrate its database, which
    /// would otherwise run against the wrong schema.
    /// </summary>
    public static InvalidOperationException NothingToMigrateInSnippet(DatabaseProvider provider)
        => new(
            $"The snippet registered nothing to migrate the {provider} database, and each snippet migrates it " +
            $"with its own code. Register a keyed {nameof(IDatabaseMigrator)} for each schema in Create, as " +
            "Add{Schema}() does.");

    /// <summary>
    /// Migrates the schema registered under <paramref name="key"/>, in a scope of its own.
    /// </summary>
    public static async Task MigrateAsync(IServiceProvider serviceProvider, object key)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredKeyedService<IDatabaseMigrator>(key).MigrateAsync();
    }
}
