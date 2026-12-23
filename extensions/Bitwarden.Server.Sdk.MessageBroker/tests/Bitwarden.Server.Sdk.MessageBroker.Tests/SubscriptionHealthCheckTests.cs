using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class SubscriptionHealthCheckTests
{
    [Fact]
    public async Task Check_IsWhatTheConsumersReport()
    {
        var readiness = new SubscriptionReadiness();
        readiness.Expect("orders/billing");
        var check = new SubscriptionHealthCheck(readiness);

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal("'orders/billing' has not started receiving yet.", result.Description);
    }
}
