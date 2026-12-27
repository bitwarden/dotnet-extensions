using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Performs a named action on a resource: <c>POST</c> to <c>{id}/actions/{action}</c>, succeeding with
/// <c>200 OK</c>, or <c>204 No Content</c> when there is nothing to return.
/// </summary>
/// <param name="action">The action's name, published in kebab case. Defaults to the method's name.</param>
/// <param name="template">
/// The resource the action is on, relative to the endpoint's group, such as <c>current</c>. Defaults to
/// <c>{id}</c>.
/// </param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StandardActionAttribute([CallerMemberName] string action = "", string template = "{id}")
    : HttpPostAttribute(Route(template, action)), IStandardOperation
{
    /// <summary>
    /// The action's name, as it appears in the route.
    /// </summary>
    public string Action { get; } = ResourceTypes.KebabCase(action);

    /// <inheritdoc />
    /// <remarks>
    /// The floor rather than the answer. An action that returns nothing is a <c>204</c>, which
    /// the convention settles once it can see the method's return type.
    /// </remarks>
    public int SuccessStatusCode => StatusCodes.Status200OK;

    /// <remarks>
    /// Built here rather than in a convention because .NET's XML comment generator keys operations by route
    /// at compile time.
    /// </remarks>
    private static string Route(string template, string action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(template);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        return $"{template.Trim('/')}/actions/{ResourceTypes.KebabCase(action)}";
    }
}
