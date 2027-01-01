namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class ReserveStockHandler(StockReservations reservations) : IMessageConsumer<ReserveStockPayload, ReserveStock>
{
    public Task HandleAsync(Envelope<ReserveStockPayload, ReserveStock> envelope, CancellationToken cancellationToken)
    {
        reservations.Handled.Enqueue((envelope.Payload.OrderId, envelope.MessageId, envelope.DeliveryCount));
        return reservations.Next?.Invoke(envelope) ?? Task.CompletedTask;
    }
}
