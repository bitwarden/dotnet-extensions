using Bitwarden.Server.Sdk.Resources;

namespace Bitwarden.Server.Sdk.Service.Tests.Endpoints;

/// <summary>
/// Reads that take the person without requiring one, which building their endpoints refuses.
/// </summary>
public static class PersonalEndpoints
{
    /// <summary>
    /// List my widgets
    /// </summary>
    /// <param name="person">Who asks.</param>
    /// <returns>Their id</returns>
    [StandardReadMany]
    public static string MyWidgets(Person person) => person.Id.ToString();

    /// <summary>
    /// List their widgets
    /// </summary>
    /// <param name="person">Who asks.</param>
    /// <returns>Their id</returns>
    [StandardReadMany]
    public static string TheirWidgets(Person person) => person.Id.ToString();
}
