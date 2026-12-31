using Azure.Messaging.ServiceBus;

namespace Bitwarden.Server.Sdk.MessageBroker;

/// <summary>
/// Which send failures retrying can never fix.
/// </summary>
public static class SendFailures
{
    /// <summary>
    /// True for a failure that sending the same message again can't fix, such as a message too
    /// large for the broker.
    /// </summary>
    public static bool IsPermanent(Exception exception) =>
        exception is ServiceBusException { Reason: ServiceBusFailureReason.MessageSizeExceeded };
}
