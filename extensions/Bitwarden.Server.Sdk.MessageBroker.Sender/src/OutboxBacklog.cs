using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender;

/// <summary>
/// Counts one database's outbox, at most once per <see cref="MessageOutboxOptions.BacklogSampleInterval"/>
/// however often it is asked.
/// </summary>
/// <remarks>
/// <para>
/// Lateness is measured from <see cref="OutboxMessage.DueAt"/>, which retries don't move, so a
/// message that keeps failing grows older, and one sent for later isn't late while it waits.
/// </para>
/// <para>
/// Due messages whose destination and type this build has no route for, once
/// <see cref="MessageOutboxOptions.BacklogDegradedAge"/> late, are counted apart: the dispatcher
/// never claims them, so they wait until a build that routes them runs, or for ever once no build
/// does (a message type removed while messages of it were still waiting).
/// </para>
/// </remarks>
internal sealed class OutboxBacklog<TContext>
    where TContext : DbContext, IMessageOutboxContext
{
    /// <summary>
    /// The most pairings of destination and type a sample names.
    /// </summary>
    internal const int UnroutedNamed = 5;

    private readonly IServiceProvider _services;
    private readonly IOptions<MessageOutboxOptions> _options;
    private readonly TimeProvider _time;
    private readonly Expression<Func<OutboxMessage, bool>> _routed;
    private readonly Expression<Func<OutboxMessage, bool>> _unrouted;
    private OutboxBacklogSample? _last;

    public OutboxBacklog(
        IServiceProvider services,
        IOptions<MessageOutboxOptions> options,
        TimeProvider time,
        OutboxMetrics metrics,
        IEnumerable<OutboxRegistration> registrations)
    {
        _services = services;
        _options = options;
        _time = time;
        var routes = OutboxRoutes.Of<TContext>(registrations).Keys;
        _routed = OutboxRoutes.Routed(routes);
        _unrouted = OutboxRoutes.Routed(routes, negate: true);
        metrics.Register(typeof(TContext).Name, () => _last);
    }

    public async Task<OutboxBacklogSample> SampleAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (_last is { } last && now - last.TakenAt < _options.Value.BacklogSampleInterval)
        {
            return last;
        }

        await using var scope = _services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<TContext>().Set<OutboxMessage>().AsNoTracking();
        var nowMs = now.ToUnixTimeMilliseconds();
        var due = outbox.Where(row => row.SetAsideAt == null && row.DueAt <= nowMs);
        var count = await due.LongCountAsync(cancellationToken);
        var oldest = count == 0 ? null : await due.MinAsync(row => (long?)row.DueAt, cancellationToken);
        var setAside = await outbox.LongCountAsync(row => row.SetAsideAt != null, cancellationToken);

        long unrouted = 0;
        long? unroutedOldest = null;
        var routedOldest = oldest;
        List<string> kinds = [];
        if (count > 0)
        {
            // Only those already BacklogDegradedAge late: a newer build's types, young during a rolling deploy, are
            // neither counted nor named with them.
            var lateMs = (now - _options.Value.BacklogDegradedAge).ToUnixTimeMilliseconds();
            var stranded = due.Where(_unrouted).Where(row => row.DueAt <= lateMs);
            unrouted = await stranded.LongCountAsync(cancellationToken);
            if (unrouted > 0)
            {
                unroutedOldest = await stranded.MinAsync(row => (long?)row.DueAt, cancellationToken);
                var pairs = await stranded
                    .Select(row => new { row.Destination, row.MessageType })
                    .Distinct()
                    .OrderBy(pair => pair.Destination).ThenBy(pair => pair.MessageType)
                    .Take(UnroutedNamed)
                    .ToListAsync(cancellationToken);
                kinds = [.. pairs.Select(pair => $"{pair.Destination} {pair.MessageType}")];
                routedOldest = await due.Where(_routed).MinAsync(row => (long?)row.DueAt, cancellationToken);
            }
        }

        return _last = new OutboxBacklogSample(count, LatenessOf(oldest), setAside, now)
        {
            Unrouted = unrouted,
            UnroutedOldestLateness = LatenessOf(unroutedOldest),
            RoutedOldestLateness = LatenessOf(routedOldest),
            UnroutedKinds = kinds,
        };

        TimeSpan? LatenessOf(long? dueAt) => dueAt is { } at ? now - DateTimeOffset.FromUnixTimeMilliseconds(at) : null;
    }
}
