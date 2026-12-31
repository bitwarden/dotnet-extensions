namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public class OrderPlacedPayload : Payload<OrderPlacedPayload, OrderPlaced, OrderPlaced>, IPayloadVariants<OrderPlacedPayload>, IPayloadWireName<OrderPlacedPayload>
{
    public static string WireName => "order.placed";
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(OrderPlaced), "v1")];
}
