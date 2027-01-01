namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public class SendReceiptPayload : Payload<SendReceiptPayload, SendReceipt, SendReceipt>, IPayloadVariants<SendReceiptPayload>, IPayloadWireName<SendReceiptPayload>
{
    public static string WireName => "send.receipt";
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(SendReceipt), "v1")];
}
