using Bitwarden.Server.Sdk.Resources;

namespace Bitwarden.Server.Sdk.Service.Tests.Endpoints;

public static class PublishedEndpoints
{
    [StandardReadOne]
    public static ResourceDocument<Widget> GetWidget(string id) =>
        StandardResponses.ReadOneResponse(new Widget { Id = id });
}
