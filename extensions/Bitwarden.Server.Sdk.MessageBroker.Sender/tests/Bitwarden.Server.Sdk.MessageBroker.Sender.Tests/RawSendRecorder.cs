namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

internal sealed class RawSendRecorder : Publisher<SendReceiptPayload, SendReceipt>
{
    public List<(byte[] Body, string MessageId)> Sent { get; } = [];

    protected override Task SendAsync(
        IReadOnlyList<Payload<SendReceiptPayload>.IVariant> variants, string messageId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The outbox sends stored bodies only.");

    protected override Task SendRawCoreAsync(ReadOnlyMemory<byte> body, string messageId, CancellationToken cancellationToken)
    {
        Sent.Add((body.ToArray(), messageId));
        return Task.CompletedTask;
    }
}
