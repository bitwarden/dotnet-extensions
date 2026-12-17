namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Registers the services a database test resolves. Passed to
/// <see cref="TestDatabaseTarget.CreateServicesAsync{TServices}"/>.
/// </summary>
public interface IDatabaseTestServices
{
    /// <summary>
    /// Adds the schema registrations, and anything else the tests need, to
    /// <see cref="DatabaseTestContext.Services"/>.
    /// </summary>
    /// <param name="context">The database under test and the services to add to.</param>
    static abstract void ConfigureServices(DatabaseTestContext context);
}
