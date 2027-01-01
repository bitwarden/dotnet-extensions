using System.Collections.Concurrent;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class StockReservations
{
    public ConcurrentQueue<(int OrderId, string MessageId, int DeliveryCount)> Handled { get; } = new();

    public Func<Envelope<ReserveStockPayload, ReserveStock>, Task>? Next { get; set; }
}
