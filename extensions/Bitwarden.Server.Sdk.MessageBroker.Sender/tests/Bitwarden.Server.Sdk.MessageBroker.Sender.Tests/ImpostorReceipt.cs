namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed record ImpostorReceipt(string Note) : ImpostorReceiptPayload.ISole;
