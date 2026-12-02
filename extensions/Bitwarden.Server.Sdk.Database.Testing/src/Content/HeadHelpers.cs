// Injected by the Bitwarden.Server.Sdk.Database.Testing build targets for head-side snippets.
// Makes Create() available as a top-level function in the user's snippet.
global using static Bitwarden.Server.Sdk.Database.Testing.Snippets.HeadHelpers;

using Bitwarden.Server.Sdk.Database.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Database.Testing.Snippets;

internal static class HeadHelpers
{
    public static HeadContext Create(Action<IServiceCollection> configureServices)
        => new(MigrationServices.Build(configureServices), MigrationServices.ReadInput());
}
