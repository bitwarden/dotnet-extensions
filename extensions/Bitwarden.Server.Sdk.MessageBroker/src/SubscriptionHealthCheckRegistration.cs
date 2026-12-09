using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers <see cref="SubscriptionHealthCheck"/> once for any host that calls <c>AddHealthChecks()</c>.
/// </summary>
internal sealed class SubscriptionHealthCheckRegistration : IConfigureOptions<HealthCheckServiceOptions>
{
    public const string Name = "Message broker subscriptions";

    /// <summary>
    /// The tag for shared state, as <c>HealthCheckTags.Monitoring</c> in Bitwarden.Server.Sdk.HealthChecks.
    /// </summary>
    public const string MonitoringTag = "monitoring";

    public void Configure(HealthCheckServiceOptions options) =>
        options.Registrations.Add(new HealthCheckRegistration(
            Name,
            provider => new SubscriptionHealthCheck(provider.GetRequiredService<SubscriptionReadiness>()),
            failureStatus: HealthStatus.Degraded,
            tags: [MonitoringTag]));
}
