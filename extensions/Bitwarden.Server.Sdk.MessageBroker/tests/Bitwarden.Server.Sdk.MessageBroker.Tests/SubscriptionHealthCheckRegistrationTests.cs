using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class SubscriptionHealthCheckRegistrationTests
{
    [Fact]
    public void TheCheckIsDegradedAndTaggedMonitoringNeverUnhealthy()
    {
        var services = new ServiceCollection();
        services.AddHealthChecks();
        services.AddMessageConsumer<MyItemPayload, MyItem, RecordingItemConsumer>("ready", "ready");
        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>().Value.Registrations,
            each => each.Name == SubscriptionHealthCheckRegistration.Name);

        Assert.Equal(HealthStatus.Degraded, registration.FailureStatus);
        Assert.Equal(["monitoring"], registration.Tags);
    }
}
