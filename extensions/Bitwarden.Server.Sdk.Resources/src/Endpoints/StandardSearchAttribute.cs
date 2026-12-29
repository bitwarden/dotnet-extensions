using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Reads the resources an expression matches: <c>POST</c> to <c>{collection}:search</c>, succeeding with
/// <c>200 OK</c>.
/// </summary>
/// <param name="collection">The collection's path, such as <c>api/v1/events</c>.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StandardSearchAttribute(string collection)
    : HttpPostAttribute(BulkRoutes.For(collection, "search")), IStandardOperation
{
    /// <inheritdoc />
    public bool IsRead => true;

    /// <inheritdoc />
    public int SuccessStatus(bool returnsValue) => StatusCodes.Status200OK;
}
