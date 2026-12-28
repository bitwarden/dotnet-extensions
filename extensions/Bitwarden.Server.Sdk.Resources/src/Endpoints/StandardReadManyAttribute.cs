using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Reads a collection: <c>GET</c> on the collection, succeeding with <c>200 OK</c>.
/// </summary>
/// <param name="template">The route relative to the endpoint's group. Defaults to the collection itself.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StandardReadManyAttribute(string template = "") : HttpGetAttribute(template), IStandardOperation
{
    /// <inheritdoc />
    public int SuccessStatus(bool returnsValue) => StatusCodes.Status200OK;

    /// <inheritdoc />
    public bool IsRead => true;
}
