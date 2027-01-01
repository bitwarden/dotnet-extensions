namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public class ImpostorReceiptPayload : Payload<ImpostorReceiptPayload, ImpostorReceipt, ImpostorReceipt>, IPayloadVariants<ImpostorReceiptPayload>, IPayloadWireName<ImpostorReceiptPayload>
{
    public static string WireName => SendReceiptPayload.WireName;
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(ImpostorReceipt), "v1")];
}
