using Bitwarden.Server.Sdk.Resources;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Service.Tests.Endpoints;

public static class FilteredEndpoints
{
    [StandardAction]
    public static string FindWidgets(Search<Widget> request) => string.Empty;

    [StandardAction]
    public static string TidyWidgets(BulkDelete<Widget> request) => string.Empty;

    [StandardSearch("api/v1/widgets")]
    public static string MatchWidgets(Query request) => string.Empty;

    [StandardSearch("api/v1/widgets")]
    public static ResourceListDocument<Widget> SearchWidgets(Search<Widget> request) =>
        new() { Data = [] };
}
