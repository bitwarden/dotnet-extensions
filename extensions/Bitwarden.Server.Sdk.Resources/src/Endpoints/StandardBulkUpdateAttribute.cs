using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Applies one change to every targeted resource: <c>POST</c> to <c>{collection}:bulk-update</c>,
/// succeeding with <c>200 OK</c>.
/// </summary>
/// <param name="collection">The collection's path, such as <c>api/v1/members</c>.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StandardBulkUpdateAttribute(string collection)
    : HttpPostAttribute(BulkRoutes.For(collection, "bulk-update")), IStandardOperation, IBulkOperation
{
    /// <inheritdoc />
    public int SuccessStatus(bool returnsValue) => StatusCodes.Status200OK;

    /// <summary>
    /// The atomicity modes the operation supports. Defaults to all-or-nothing.
    /// </summary>
    /// <remarks>
    /// A request asking for a mode the operation does not support is refused with a <c>422</c>.
    /// </remarks>
    public Atomicity Supports { get; set; } = Atomicity.AllOrNothing;

    /// <inheritdoc cref="StandardBulkActionAttribute.Targeting"/>
    public Targeting Targeting { get; set; } = Targeting.Either;
}
