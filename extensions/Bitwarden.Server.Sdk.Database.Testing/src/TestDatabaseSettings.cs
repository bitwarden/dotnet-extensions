namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// One entry of the <c>Databases</c> configuration section.
/// </summary>
internal sealed record TestDatabaseSettings(DatabaseProvider Provider, bool Enabled, string? ConnectionString);
