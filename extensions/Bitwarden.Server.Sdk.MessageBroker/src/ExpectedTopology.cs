using System.Text.Json.Nodes;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// What a service's registrations need to exist on its broker, read from the infrastructure
/// requirements they declare (<see cref="MessagingRequirements"/>).
/// </summary>
/// <param name="Topics">The topics it publishes to, which it owns.</param>
/// <param name="Subscriptions">The subscriptions it reads.</param>
/// <param name="SubscriptionFamilies">Each family a subscription takes, which its filter or bindings admit.</param>
/// <param name="CommandQueues">Its own command queues, which it reads.</param>
/// <param name="SentToQueues">Other services' command queues it sends to.</param>
internal sealed record ExpectedTopology(
    IReadOnlyList<string> Topics,
    IReadOnlyList<(string Topic, string Subscription)> Subscriptions,
    IReadOnlyList<(string Topic, string Subscription, string Family)> SubscriptionFamilies,
    IReadOnlyList<string> CommandQueues,
    IReadOnlyList<string> SentToQueues)
{
    public bool IsEmpty => Topics.Count == 0 && Subscriptions.Count == 0 && CommandQueues.Count == 0 && SentToQueues.Count == 0;

    public static ExpectedTopology From(IReadOnlyDictionary<string, IReadOnlyList<JsonObject>> requirements)
    {
        IEnumerable<JsonObject> Of(string kind) => requirements.TryGetValue(kind, out var list) ? list : [];
        static string Value(JsonObject requirement, string key) => (string)requirement[key]!;

        return new ExpectedTopology(
            [.. Of(MessagingRequirements.Topic).Select(requirement => Value(requirement, "topic")).Order(StringComparer.Ordinal)],
            [.. Of(MessagingRequirements.Subscription).Select(requirement => (Value(requirement, "topic"), Value(requirement, "subscription")))
                .OrderBy(subscription => subscription.Item1, StringComparer.Ordinal).ThenBy(subscription => subscription.Item2, StringComparer.Ordinal)],
            [.. Of(MessagingRequirements.Subscription).Select(requirement => (Value(requirement, "topic"), Value(requirement, "subscription"), Value(requirement, "family")))
                .OrderBy(family => family.Item1, StringComparer.Ordinal).ThenBy(family => family.Item2, StringComparer.Ordinal).ThenBy(family => family.Item3, StringComparer.Ordinal)],
            [.. Of(MessagingRequirements.CommandQueue).Select(requirement => Value(requirement, "queue")).Order(StringComparer.Ordinal)],
            [.. Of(MessagingRequirements.CommandSend).Select(requirement => Value(requirement, "queue")).Distinct().Order(StringComparer.Ordinal)]);
    }
}
