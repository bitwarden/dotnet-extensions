using Bitwarden.Server.Sdk.Resources;

namespace Bitwarden.Server.Sdk.Service.Tests.Endpoints;

public static class PersonalEndpoints
{
    [StandardReadMany]
    public static string MyWidgets(Person person) => person.Id.ToString();

    [StandardReadMany]
    public static string TheirWidgets(Person person) => person.Id.ToString();
}
