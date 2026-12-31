namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed record SendReceipt(int OrderId) : SendReceiptPayload.ISole;
