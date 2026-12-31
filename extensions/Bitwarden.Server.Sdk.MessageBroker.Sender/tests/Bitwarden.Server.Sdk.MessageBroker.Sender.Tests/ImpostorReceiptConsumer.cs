namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class ImpostorReceiptConsumer : IMessageConsumer<ImpostorReceiptPayload, ImpostorReceipt>
{
    public Task HandleAsync(Envelope<ImpostorReceiptPayload, ImpostorReceipt> envelope, CancellationToken cancellationToken) => Task.CompletedTask;
}
