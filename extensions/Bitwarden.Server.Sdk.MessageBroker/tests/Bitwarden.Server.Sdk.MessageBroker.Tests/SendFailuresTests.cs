using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public sealed class SendFailuresTests
{
    [Fact]
    public void MessageTooLargeForTheBrokerIsPermanent()
    {
        Assert.True(SendFailures.IsPermanent(
            new ServiceBusException("The message is too large.", ServiceBusFailureReason.MessageSizeExceeded)));
    }

    [Fact]
    public void ServiceBusFailureThatMayClearIsNotPermanent()
    {
        Assert.False(SendFailures.IsPermanent(
            new ServiceBusException("The queue doesn't exist.", ServiceBusFailureReason.MessagingEntityNotFound)));
    }

    [Fact]
    public void UnavailableBrokerIsNotPermanent()
    {
        Assert.False(SendFailures.IsPermanent(new BrokerUnavailableException("orders", new TimeoutException())));
    }
}
