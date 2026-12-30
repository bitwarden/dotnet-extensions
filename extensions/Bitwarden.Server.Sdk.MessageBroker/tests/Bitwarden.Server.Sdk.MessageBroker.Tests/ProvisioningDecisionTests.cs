using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Environment.Setup;
using Bitwarden.Server.Sdk.Infrastructure;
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

    [Fact(Timeout = 30 * 1000)]
    public async Task AnUnexpectedErrorStopsTheServiceWithoutReleasingItsConsumers()
    {
        using var host = TopologyCheckTests.Build(
            new() { ["RabbitUri"] = "amqp://guest:guest@localhost:1/", ["AutoProvisionTopology"] = "true" },
            services =>
            {
                services.AddPublisher<UserCreatedPayload, UserCreated>("user.events");
                services.Configure<InfrastructureOptions>(_ => throw new InvalidOperationException("Unreadable requirements"));
            },
            out _);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await TopologyCheckTests.WaitForStopAsync(host);

        Assert.False(host.Services.GetRequiredService<TopologyGate>().WaitAsync("user.events/vault", CancellationToken.None).IsCompleted);
    }
}
