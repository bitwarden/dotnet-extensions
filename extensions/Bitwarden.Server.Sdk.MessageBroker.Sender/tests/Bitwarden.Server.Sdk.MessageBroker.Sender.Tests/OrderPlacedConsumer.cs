namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class OrderPlacedConsumer(Received received) : IMessageConsumer<OrderPlacedPayload, OrderPlaced>
{
    public Task HandleAsync(Envelope<OrderPlacedPayload, OrderPlaced> envelope, CancellationToken cancellationToken)
    {
        received.Messages.Enqueue((OrderPlacedPayload.WireName, envelope.Payload.OrderId, envelope.MessageId));
        return Task.CompletedTask;
    }
}
