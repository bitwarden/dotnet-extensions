using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Replaces many resources wholesale: <c>POST</c> to <c>{collection}:bulk-replace</c>, succeeding with
/// <c>200 OK</c>.
/// </summary>
/// <param name="collection">The collection's path, such as <c>api/v1/members</c>.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StandardBulkReplaceAttribute(string collection)
    : HttpPostAttribute(BulkRoutes.For(collection, "bulk-replace")), IStandardOperation, IBulkOperation
{
    /// <inheritdoc cref="StandardBulkUpdateAttribute.Supports"/>
    public Atomicity Supports { get; set; } = Atomicity.AllOrNothing;

    /// <inheritdoc />
    Targeting IBulkOperation.Targeting => Targeting.Either;

    /// <inheritdoc />
    public int SuccessStatus(bool returnsValue) => StatusCodes.Status200OK;
}
