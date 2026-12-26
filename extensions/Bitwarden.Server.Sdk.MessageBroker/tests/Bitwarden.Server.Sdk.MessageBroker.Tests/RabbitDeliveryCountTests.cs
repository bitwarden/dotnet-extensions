using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class RabbitDeliveryCountTests
{
    [Theory]
    [InlineData(0L, 1)]
    [InlineData(2L, 3)]
    public void Read_DeliveryCountHeader_IsTheFailedDeliveriesPlusOne(object header, int expected)
    {
        var headers = new Dictionary<string, object?> { ["x-delivery-count"] = header };

        Assert.Equal(expected, RabbitDeliveryCount.Read(headers, redelivered: true));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void Read_ClassicQueueWithoutTheHeader_UsesTheRedeliveredFlag(bool redelivered, int expected)
    {
        Assert.Equal(expected, RabbitDeliveryCount.Read(new Dictionary<string, object?>(), redelivered));
        Assert.Equal(expected, RabbitDeliveryCount.Read(null, redelivered));
    }
}
