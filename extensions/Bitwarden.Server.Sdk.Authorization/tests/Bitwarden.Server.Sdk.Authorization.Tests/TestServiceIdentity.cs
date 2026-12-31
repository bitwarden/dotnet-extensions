using Bitwarden.Server.Sdk.Context;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

internal sealed class TestServiceIdentity(bool isProductService) : IServiceIdentity
{
    public string Name => "test-service";

    public string Title => "Test Service";

    public bool IsProductService => isProductService;
}
