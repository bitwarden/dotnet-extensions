using Bitwarden.Server.Sdk.Context;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// Registers a <see cref="TestServiceIdentity"/>, which <c>AddCallerAuthorization</c> reads the kind of service from.
/// </summary>
internal static class TestServiceIdentities
{
    /// <summary>
    /// Registers the service's identity as a product service or a domain service.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="isProductService">Whether it is a product service.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddTestServiceIdentity(this IServiceCollection services, bool isProductService) =>
        services.AddSingleton<IServiceIdentity>(new TestServiceIdentity(isProductService));
}
