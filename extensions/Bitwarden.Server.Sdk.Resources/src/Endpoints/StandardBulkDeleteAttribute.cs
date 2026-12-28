using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Removes every targeted resource: <c>POST</c> to <c>{collection}:bulk-delete</c>, succeeding with
/// <c>200 OK</c>.
/// </summary>
/// <param name="collection">The collection's path, such as <c>api/v1/members</c>.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StandardBulkDeleteAttribute(string collection)
    : HttpPostAttribute(BulkRoutes.For(collection, "bulk-delete")), IStandardOperation, IBulkOperation
{
    /// <inheritdoc cref="StandardBulkUpdateAttribute.Supports"/>
    public Atomicity Supports { get; set; } = Atomicity.AllOrNothing;

    /// <inheritdoc cref="StandardBulkActionAttribute.Targeting"/>
    public Targeting Targeting { get; set; } = Targeting.Either;

    /// <inheritdoc />
    public int SuccessStatus(bool returnsValue) => StatusCodes.Status200OK;
}
