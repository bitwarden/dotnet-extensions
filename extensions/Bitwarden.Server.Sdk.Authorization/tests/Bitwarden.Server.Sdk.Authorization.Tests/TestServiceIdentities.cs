using Bitwarden.Server.Sdk.Context;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

internal static class TestServiceIdentities
{
    public static IServiceCollection AddTestServiceIdentity(this IServiceCollection services, bool isProductService) =>
        services.AddSingleton<IServiceIdentity>(new TestServiceIdentity(isProductService));
}
