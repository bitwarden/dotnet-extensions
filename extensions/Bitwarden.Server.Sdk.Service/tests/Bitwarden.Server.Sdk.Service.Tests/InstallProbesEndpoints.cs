using Bitwarden.Server.Sdk.Resources;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Bitwarden.Server.Sdk.Service.Tests;

public static class InstallProbesEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var probes = endpoints.MapGroup("api/v1/install-probes").WithStandards();
        probes.MapGet("self-hosted-only", GetSelfHostedOnly);
        probes.MapGet("cloud-only", GetCloudOnly);
    }

    [StandardReadOne("self-hosted-only")]
    [SelfHostedOnly]
    public static ResourceDocument<InstallProbe> GetSelfHostedOnly() =>
        StandardResponses.ReadOneResponse(new InstallProbe { Id = "self-hosted-only" });

    [StandardReadOne("cloud-only")]
    [NotSelfHostedOnly]
    public static ResourceDocument<InstallProbe> GetCloudOnly() =>
        StandardResponses.ReadOneResponse(new InstallProbe { Id = "cloud-only" });
}
