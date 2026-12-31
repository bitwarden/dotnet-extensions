namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public class ReserveStockPayload : Payload<ReserveStockPayload, ReserveStock, ReserveStock>, IPayloadVariants<ReserveStockPayload>, IPayloadWireName<ReserveStockPayload>
{
    public static string WireName => "reserve.stock";
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(ReserveStock), "v1")];
}
