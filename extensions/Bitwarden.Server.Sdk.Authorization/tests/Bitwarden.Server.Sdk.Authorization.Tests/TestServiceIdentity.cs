using Bitwarden.Server.Sdk.Context;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// A service's identity, a product service or a domain service as a test says.
/// </summary>
/// <param name="isProductService">Whether it is a product service.</param>
internal sealed class TestServiceIdentity(bool isProductService) : IServiceIdentity
{
    public string Name => "test-service";

    public string Title => "Test Service";

    public bool IsProductService => isProductService;
}
