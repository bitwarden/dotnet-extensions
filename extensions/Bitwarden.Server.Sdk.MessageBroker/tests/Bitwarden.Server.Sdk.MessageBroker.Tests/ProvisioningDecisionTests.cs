using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Environment.Setup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class ProvisioningDecisionTests
{
    private sealed class FakeEnvironment(bool selfHosted) : IBitwardenEnvironment
    {
        public string Version => "0.0.0";
        public string? GitHash => null;
        public bool SelfHosted => selfHosted;
        public string? SelfHostFlavor => selfHosted ? "lite" : null;
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    public void ASelfHostedServiceProvisionsUnlessTheSettingSaysOtherwise(bool? setting, bool selfHosted, bool provisions)
    {
        var options = new MessagingOptions { RabbitUri = "amqp://localhost/", AutoProvisionTopology = setting };

        Assert.Equal(provisions, TopologyStartupService.ShouldProvision(options, () => new FakeEnvironment(selfHosted)));
    }

    [Fact]
    public void TheInMemoryChannelIsNeverProvisioned()
    {
        Assert.False(TopologyStartupService.ShouldProvision(new MessagingOptions { AutoProvisionTopology = true }, () => new FakeEnvironment(true)));
    }

    [Fact]
    public void ASelfHostedHostProvisionsByDefault()
    {
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["RabbitUri"] = "amqp://guest:guest@localhost:1/" }))
            .ConfigureServices(services =>
            {
                services.AddPublisher<UserCreatedPayload, UserCreated>("user.events");
                services.AddOptions<MessagingOptions>().BindConfiguration("");
                services.Configure<SelfHostDetails>(details => details.MakeSelfHost("lite"));
            })
            .Build();

        Assert.True(host.Services.GetRequiredService<TopologyGate>().Provisions);
    }
}
