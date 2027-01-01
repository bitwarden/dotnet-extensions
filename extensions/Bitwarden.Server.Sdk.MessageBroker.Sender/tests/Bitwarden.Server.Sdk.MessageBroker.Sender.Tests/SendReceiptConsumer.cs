namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class SendReceiptConsumer(Received received) : IMessageConsumer<SendReceiptPayload, SendReceipt>
{
    public Task HandleAsync(Envelope<SendReceiptPayload, SendReceipt> envelope, CancellationToken cancellationToken)
    {
        received.Messages.Enqueue((SendReceiptPayload.WireName, envelope.Payload.OrderId, envelope.MessageId));
        return Task.CompletedTask;
    }
}
