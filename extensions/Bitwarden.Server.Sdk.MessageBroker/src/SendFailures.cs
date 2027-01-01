using Azure.Messaging.ServiceBus;

namespace Bitwarden.Server.Sdk.MessageBroker;

/// <summary>
/// Which send failures retrying can never fix.
/// </summary>
public static class SendFailures
{
    /// <summary>
    /// True for a failure that sending the same message again is known not to fix: today, only Azure
    /// Service Bus refusing a message as too large. False means the failure isn't known to be permanent.
    /// </summary>
    public static bool IsPermanent(Exception exception) =>
        exception is ServiceBusException { Reason: ServiceBusFailureReason.MessageSizeExceeded };
}
