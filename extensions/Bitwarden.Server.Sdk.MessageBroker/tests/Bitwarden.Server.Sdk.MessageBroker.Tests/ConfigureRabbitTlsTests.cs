using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class ConfigureRabbitTlsTests
{
    [Fact]
    public void AServiceProviderWithoutConfiguration_LeavesNoAuthority()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var options = new RabbitTls();

        new ConfigureRabbitTls(services).Configure(options);

        Assert.Empty(options.Authorities);
    }
}
