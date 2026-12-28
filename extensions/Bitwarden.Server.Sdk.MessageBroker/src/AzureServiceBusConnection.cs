using Azure.Core;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Owns the shared <see cref="ServiceBusClient"/> for the lifetime of the host. Wrapped as an
/// internal type so this package does not register the Azure SDK's <see cref="ServiceBusClient"/>
/// into the consuming app's container, where it could collide with the app's own Service Bus
/// client registration.
/// </summary>
internal sealed class AzureServiceBusConnection : IAsyncDisposable
{
    private readonly CancellationTokenSource _closed = new();
    private readonly Lazy<ServiceBusAdministrationClient> _administration;
    private volatile bool _isClosing;

    public ServiceBusClient Client { get; }

    /// <summary>
    /// True once the connection has started to close. Subscribers read it to tell a shutdown from
    /// a broker failure, whatever the Azure SDK surfaces while the client closes.
    /// </summary>
    public bool IsClosing => _isClosing;

    /// <summary>
    /// Cancelled after the client is disposed. Closing the client ends a receive that is waiting
    /// for a message, but not one still opening its link; subscribers stop waiting for a receive
    /// once this is cancelled.
    /// </summary>
    public CancellationToken Closed => _closed.Token;

    /// <param name="options">The connection string, or the namespace to reach with a token credential.</param>
    /// <param name="credential">The credential for a namespace; not used with a connection string.</param>
    public AzureServiceBusConnection(
        IOptions<MessagingOptions> options,
        [FromKeyedServices(MessageBrokerKeys.Credential)] TokenCredential? credential = null)
    {
        var value = options.Value;
        if (!string.IsNullOrEmpty(value.AzureServiceBusConnectionString))
        {
            Client = new ServiceBusClient(value.AzureServiceBusConnectionString);
            _administration = new(() => new ServiceBusAdministrationClient(value.AzureServiceBusConnectionString));
            return;
        }
        Credential = credential ?? throw new InvalidOperationException(MessagingCredentialValidator.Missing);
        Client = new ServiceBusClient(value.AzureServiceBusFullyQualifiedNamespace, Credential);
        _administration = new(() => new ServiceBusAdministrationClient(value.AzureServiceBusFullyQualifiedNamespace, Credential));
    }

    internal AzureServiceBusConnection(ServiceBusClient client, ServiceBusAdministrationClient? administration = null)
    {
        Client = client;
        _administration = new(() => administration ?? throw new InvalidOperationException("No administration client was given."));
    }

    /// <summary>
    /// The client that creates topics, subscriptions and queues, which needs the Manage right: a connection
    /// string's policy, or the Azure Service Bus Data Owner role for a credential.
    /// </summary>
    internal ServiceBusAdministrationClient Administration => _administration.Value;

    /// <summary>
    /// The credential the client was built with, or null when it uses a connection string.
    /// </summary>
    internal TokenCredential? Credential { get; }

    public async ValueTask DisposeAsync()
    {
        _isClosing = true;

        // Dispose the client before cancelling: a receiver that closes while the client is still
        // open waits on its link, and the client's own close would then leave it waiting.
        await Client.DisposeAsync();

        // _closed is never disposed: a subscriber that starts after the connection closed still
        // reads Closed, and a source with no timer holds nothing to release.
        _closed.Cancel();
    }
}
