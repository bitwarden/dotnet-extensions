using System.Collections.Concurrent;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class Received
{
    public ConcurrentQueue<(string Type, int OrderId, string MessageId)> Messages { get; } = new();

    public async Task<(string Type, int OrderId, string MessageId)> WaitForAsync(int orderId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var message in Messages)
            {
                if (message.OrderId == orderId)
                {
                    return message;
                }
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException($"Order {orderId} was never received.");
    }
}
