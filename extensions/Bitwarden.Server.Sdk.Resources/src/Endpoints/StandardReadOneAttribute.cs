using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Reads one resource: <c>GET</c> by identifier, succeeding with <c>200 OK</c>.
/// </summary>
/// <param name="template">The route relative to the endpoint's group. Defaults to the identifier.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StandardReadOneAttribute(string template = "{id}") : HttpGetAttribute(template), IStandardOperation
{
    /// <inheritdoc />
    public int SuccessStatus(bool returnsValue) => StatusCodes.Status200OK;

    /// <inheritdoc />
    public bool IsRead => true;
}
