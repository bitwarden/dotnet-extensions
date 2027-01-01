namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

// No test registers this type through the outbox.
public sealed record RefundIssued(int OrderId) : RefundIssuedPayload.ISole;
