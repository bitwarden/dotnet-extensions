using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Extension methods for sending messages between services in one process, without a broker.
/// </summary>
public static class InProcessMessagingServiceCollectionExtensions
{
    /// <summary>
    /// Sends and receives this service's messages through <paramref name="messaging"/>, which every service in the process
    /// shares, instead of a broker.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For a host that runs several services in one process. Configuration can't choose it, and a service that also
    /// configures a broker refuses to start. Call it after the service's own registrations: the subscriptions and command
    /// queues it declares then exist before any service sends, so no message is sent while a receiver is still missing.
    /// </para>
    /// <para>
    /// A send returns once every receiving consumer has settled the message (<see cref="InProcessMessaging"/>), so send
    /// through an outbox, which keeps the message until then.
    /// </para>
    /// </remarks>
    /// <param name="services">The service's service collection.</param>
    /// <param name="messaging">The process's topics and command queues.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddInProcessMessaging(this IServiceCollection services, InProcessMessaging messaging)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(messaging);

        var registered = services.FirstOrDefault(d => d.ServiceType == typeof(InProcessMessaging))?.ImplementationInstance;
        if (registered is not null && !ReferenceEquals(registered, messaging))
        {
            throw new InvalidOperationException("This service already sends through another process's in-process messaging.");
        }

        if (registered is null)
        {
            services.AddSingleton(messaging);
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MessagingOptions>, NoBrokerBeside>());
        }

        foreach (var descriptor in services)
        {
            switch (descriptor.ImplementationInstance)
            {
                case BrokerTopologyDeclaration { SubscriptionName: { } subscription } declaration:
                    messaging.Subscription(declaration.TopicName, subscription, declaration.FamilyWireName);
                    break;
                case CommandQueueDeclaration { IsConsumer: true } declaration:
                    messaging.CommandQueue(declaration.QueueName);
                    break;
            }
        }

        return services;
    }

    /// <summary>
    /// Refuses a broker configured beside in-process messaging: a message would go to one or the other.
    /// </summary>
    private sealed class NoBrokerBeside : IValidateOptions<MessagingOptions>
    {
        public ValidateOptionsResult Validate(string? name, MessagingOptions options) =>
            options.UsesAzureServiceBus || !string.IsNullOrEmpty(options.RabbitUri)
                ? ValidateOptionsResult.Fail(
                    "The service sends its messages in process, and a broker is configured as well. Remove the broker's "
                    + "settings (RabbitUri, AzureServiceBusConnectionString, AzureServiceBusFullyQualifiedNamespace).")
                : ValidateOptionsResult.Success;
    }
}
