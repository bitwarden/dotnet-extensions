using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

internal static class CallerContexts
{
    public static IContext For(IHttpContextAccessor accessor, bool isProductService = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(accessor);
        services.AddSingleton<IServiceIdentity>(new Identity(isProductService));
        services.AddCallerAuthorization();

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IContext>();
    }

    private sealed class Identity(bool isProductService) : IServiceIdentity
    {
        public string Name => "context-test-service";

        public string Title => "Context Test Service";

        public bool IsProductService => isProductService;
    }
}
