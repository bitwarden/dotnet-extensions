namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public class RefundIssuedPayload : Payload<RefundIssuedPayload, RefundIssued, RefundIssued>, IPayloadVariants<RefundIssuedPayload>, IPayloadWireName<RefundIssuedPayload>
{
    public static string WireName => "refund.issued";
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(RefundIssued), "v1")];
}
