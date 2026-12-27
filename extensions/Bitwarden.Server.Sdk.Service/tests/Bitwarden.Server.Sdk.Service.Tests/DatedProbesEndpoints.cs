using Bitwarden.Server.Sdk.Resources;
using Microsoft.AspNetCore.Builder;

namespace Bitwarden.Server.Sdk.Service.Tests;

public static class DatedProbesEndpoints
{
    public static void Map(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints) =>
        endpoints.MapGroup("api/v1/dated-probes").WithStandards().MapGet("current", GetCurrent);

    [StandardReadOne("current")]
    public static ResourceDocument<DatedProbe> GetCurrent() =>
        StandardResponses.ReadOneResponse(new DatedProbe
        {
            Id = "current",
            At = new DateTimeOffset(2026, 10, 11, 14, 0, 0, TimeSpan.FromHours(2)).AddTicks(1_234_567),
            Whole = new DateTimeOffset(2026, 10, 11, 12, 0, 0, TimeSpan.Zero),
        });
}
