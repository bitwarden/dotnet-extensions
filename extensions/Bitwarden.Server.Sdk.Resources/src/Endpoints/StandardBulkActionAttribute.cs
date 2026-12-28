using System.Runtime.CompilerServices;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Invokes an action upon every targeted resource: <c>POST</c> to <c>{collection}:bulk-{action}</c>,
/// succeeding with <c>200 OK</c>.
/// </summary>
/// <param name="collection">The collection's path, such as <c>api/v1/members</c>.</param>
/// <param name="action">The action's name, published in kebab case. Defaults to the method's name.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StandardBulkActionAttribute(
    string collection,
    [CallerMemberName] string action = "")
    : HttpPostAttribute(BulkRoutes.ForAction(collection, action)), IStandardOperation, IBulkOperation
{
    /// <inheritdoc />
    public int SuccessStatus(bool returnsValue) => StatusCodes.Status200OK;

    /// <summary>
    /// The action's name, as it appears in the route after <c>bulk-</c>.
    /// </summary>
    public string Action { get; } = ResourceTypes.KebabCase(action);

    /// <inheritdoc cref="StandardBulkUpdateAttribute.Supports"/>
    public Atomicity Supports { get; set; } = Atomicity.AllOrNothing;

    /// <summary>
    /// The ways a caller may name the resources. Defaults to either.
    /// </summary>
    public Targeting Targeting { get; set; } = Targeting.Either;
}
