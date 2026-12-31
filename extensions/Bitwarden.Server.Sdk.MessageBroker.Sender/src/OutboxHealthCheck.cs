using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender;

/// <summary>
/// Whether an outbox's messages are leaving: degraded once the longest-waiting due message is
/// <see cref="MessageOutboxOptions.BacklogDegradedAge"/> late, unhealthy once it is
/// <see cref="MessageOutboxOptions.BacklogUnhealthyAge"/> late or any message has been set aside.
/// </summary>
/// <remarks>
/// <para>
/// Late messages whose destination and type this build has no route for are named, as this build
/// will never send them: during a rolling deploy a newer build sends its own types well inside
/// <see cref="MessageOutboxOptions.BacklogDegradedAge"/>, so only stranded ones are reported.
/// </para>
/// <para>
/// Tagged <c>monitoring</c>, so a host leaves it out of readiness: every instance drains the same
/// table. The description and data hold counts, ages, destinations, message types and the
/// database's name only.
/// </para>
/// </remarks>
internal sealed class OutboxHealthCheck<TContext>(OutboxBacklog<TContext> backlog, IOptions<MessageOutboxOptions> options) : IHealthCheck
    where TContext : DbContext, IMessageOutboxContext
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var name = typeof(TContext).Name;
        var sample = await backlog.SampleAsync(cancellationToken);
        var data = new Dictionary<string, object>
        {
            ["pending"] = sample.Due,
            ["oldestAgeSeconds"] = (long)(sample.OldestLateness?.TotalSeconds ?? 0),
            ["setAside"] = sample.SetAside,
            ["unrouted"] = sample.Unrouted,
        };

        var status = HealthStatus.Healthy;
        List<string> problems = [];
        if (sample.SetAside > 0)
        {
            status = HealthStatus.Unhealthy;
            problems.Add($"{sample.SetAside} message(s) in {name}'s outbox were set aside and won't be sent.");
        }

        if (sample.UnroutedOldestLateness is { } stranded && StatusOf(stranded) is { } strandedStatus)
        {
            status = Worse(status, strandedStatus);
            problems.Add(
                $"{sample.Unrouted} due message(s) in {name}'s outbox have a destination and type this build has no " +
                $"route for ({string.Join(", ", sample.UnroutedKinds)}), so it won't send them; the oldest is " +
                $"{stranded:d\\.hh\\:mm\\:ss} late. Register a route for them, or delete them if no build sends that type anymore.");
        }

        if (sample.RoutedOldestLateness is { } late && StatusOf(late) is { } lateStatus)
        {
            status = Worse(status, lateStatus);
            problems.Add($"{sample.Due - sample.Unrouted} message(s) are due in {name}'s outbox; the oldest is {late:d\\.hh\\:mm\\:ss} late.");
        }

        return new HealthCheckResult(status, problems.Count == 0 ? null : string.Join(" ", problems), data: data);
    }

    private HealthStatus? StatusOf(TimeSpan late) =>
        late >= options.Value.BacklogUnhealthyAge
            ? HealthStatus.Unhealthy
            : late >= options.Value.BacklogDegradedAge
                ? HealthStatus.Degraded
                : null;

    private static HealthStatus Worse(HealthStatus first, HealthStatus second) => first < second ? first : second;
}
