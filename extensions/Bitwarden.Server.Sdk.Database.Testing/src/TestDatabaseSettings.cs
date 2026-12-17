namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// One entry of the <c>Databases</c> configuration section. <see cref="Name"/> is the entry's <c>Name</c>,
/// or its provider's name when it has none.
/// </summary>
internal sealed record TestDatabaseSettings(DatabaseProvider Provider, string Name, bool Enabled, string? ConnectionString);
