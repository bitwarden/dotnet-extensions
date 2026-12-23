using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// What <see cref="TestDatabaseTarget.CreateServicesAsync(System.Action{DatabaseTestContext}, bool)"/> hands to
/// the caller's registrations, such as <see cref="IDatabaseTestServices.ConfigureServices"/>.
/// </summary>
public sealed class DatabaseTestContext
{
    /// <summary>
    /// The database the services are built against. For isolated services, each
    /// schema has a database of its own on this database's server, which <see cref="DatabaseOptions"/> names.
    /// </summary>
    public required TestDatabase Database { get; init; }

    /// <summary>
    /// The configuration the databases were read from.
    /// </summary>
    public required IConfiguration Configuration { get; init; }

    /// <summary>
    /// The services being built. They already hold logging with no
    /// providers, the <see cref="TestDatabase"/>, and <see cref="DatabaseOptions"/> for every name
    /// pointing at it.
    /// </summary>
    public required IServiceCollection Services { get; init; }
}
