// Injected by the Bitwarden.Server.Sdk.Database.Testing build targets for base-side snippets.
// Makes Create() available as a top-level function in the user's snippet.
global using static Bitwarden.Server.Sdk.Database.Testing.Snippets.BaseHelpers;

using Bitwarden.Server.Sdk.Database.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Database.Testing.Snippets;

internal static class BaseHelpers
{
    public static BaseContext Create(Action<IServiceCollection> configureServices)
    {
        var context = new BaseContext(MigrationServices.Build(configureServices));

        // Written when the program exits normally, so the snippet can fill Output until then.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => MigrationServices.WriteOutput(context.Output);

        return context;
    }
}
