namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Builds the dependency-injection service keys used by the message broker.</summary>
/// <remarks>
/// A single topic can carry multiple payload families, so each registered
/// <see cref="Publisher{TPayload, TCeiling}"/> is keyed by a composite of the topic name and the
/// payload's <see cref="IPayloadWireName{TSelf}.WireName"/>. Use this helper when resolving
/// publishers programmatically so the composite format stays in one place.
/// </remarks>
public static class MessageBrokerKeys
{
    /// <summary>
    /// Returns the service key under which <c>AddPublisher&lt;TPayload, TCeiling&gt;(topic)</c>
    /// registers its <see cref="Publisher{TPayload, TCeiling}"/>. The returned string has the
    /// shape <c>"{topic}#{WireName}"</c>. A <see cref="Microsoft.Extensions.DependencyInjection.FromKeyedServicesAttribute"/>
    /// at an injection site must spell this literally — attribute arguments must be compile-time
    /// constants, so the helper is only available for programmatic resolution.
    /// </summary>
    public static string Publisher<TPayload>(string topic)
        where TPayload : IPayloadWireName<TPayload>
        => $"{topic}#{TPayload.WireName}";

    /// <summary>
    /// The service key under which an app registers the <c>Azure.Core.TokenCredential</c>
    /// the message broker uses for an Azure Service Bus namespace
    /// (<see cref="MessagingOptions.AzureServiceBusFullyQualifiedNamespace"/>):
    /// <c>services.AddKeyedSingleton&lt;TokenCredential&gt;(MessageBrokerKeys.Credential, credential)</c>.
    /// Required with a namespace. Keyed, so a credential registered for something else is never used
    /// for the broker.
    /// </summary>
    public const string Credential = "Bitwarden.Server.Sdk.MessageBroker";

    /// <summary>
    /// The key of a topic subscription's subscriber, consumer and readiness.
    /// </summary>
    internal static string Subscription(string topic, string subscription) => $"{topic}/{subscription}";

    /// <summary>
    /// Returns the service key under which <c>AddDirectPublisher</c> and <c>AddDirectCommandSender</c>
    /// register the publisher that sends straight to the broker. Only an outbox resolves it: a message
    /// sent through it doesn't wait for the caller's change to commit.
    /// </summary>
    public static string DirectPublisher<TPayload>(string destination)
        where TPayload : IPayloadWireName<TPayload>
        => $"direct:{Publisher<TPayload>(destination)}";
}
