namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed record OrderPlaced(int OrderId) : OrderPlacedPayload.ISole;
