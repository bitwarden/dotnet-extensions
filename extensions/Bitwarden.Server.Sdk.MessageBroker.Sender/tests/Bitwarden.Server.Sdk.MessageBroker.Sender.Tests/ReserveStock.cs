namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed record ReserveStock(int OrderId) : ReserveStockPayload.ISole;
