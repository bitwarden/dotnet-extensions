namespace Bitwarden.Server.Sdk.MessageBroker.Sender;

/// <summary>
/// What waited in an outbox when it was last counted.
/// </summary>
/// <param name="Due">Messages due and not yet sent.</param>
/// <param name="OldestLateness">How long the longest-waiting of them has waited past when it was due; null when none.</param>
/// <param name="SetAside">Messages set aside.</param>
/// <param name="TakenAt">When.</param>
internal sealed record OutboxBacklogSample(long Due, TimeSpan? OldestLateness, long SetAside, DateTimeOffset TakenAt)
{
    /// <summary>
    /// Of the messages due, those whose destination and type this build has no route for, which
    /// its dispatcher never claims, once <see cref="MessageOutboxOptions.BacklogDegradedAge"/> late.
    /// </summary>
    public long Unrouted { get; init; }

    /// <summary>
    /// How long the longest-waiting unrouted message has waited past when it was due; null when none.
    /// </summary>
    public TimeSpan? UnroutedOldestLateness { get; init; }

    /// <summary>
    /// How long the longest-waiting due message this build can send has waited past when it was due;
    /// null when none.
    /// </summary>
    public TimeSpan? RoutedOldestLateness { get; init; }

    /// <summary>
    /// The unrouted messages' destinations and types, as <c>"{destination} {type}"</c>, at most
    /// <see cref="OutboxBacklog{TContext}.UnroutedNamed"/> of them. Never their contents.
    /// </summary>
    public IReadOnlyList<string> UnroutedKinds { get; init; } = [];
}
