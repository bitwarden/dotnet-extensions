using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Derives an operation's identifier and documented response type from its handler.
/// </summary>
internal static class StandardOperationShape
{
    /// <summary>
    /// The version that adds no suffix to an operation identifier.
    /// </summary>
    private const string FirstVersion = "v1";

    /// <summary>
    /// Matches a major-version path segment, such as <c>v1</c> or <c>v2</c>.
    /// </summary>
    private static readonly Regex VersionSegment = new(@"(?:^|/)(v\d+)(?:/|$)", RegexOptions.Compiled);

    /// <summary>
    /// Whether a handler with this return type returns no value.
    /// </summary>
    internal static bool ReturnsNothing(Type returnType) =>
        returnType == typeof(void) || returnType == typeof(Task) || returnType == typeof(ValueTask);

    /// <summary>
    /// Reduces a handler's declared return type to the type sent to the caller, or null when none is known.
    /// </summary>
    internal static Type? UnwrapReturnType(Type returnType)
    {
        if (ReturnsNothing(returnType))
        {
            return null;
        }

        if (returnType.IsGenericType)
        {
            var definition = returnType.GetGenericTypeDefinition();

            if (definition == typeof(Task<>) || definition == typeof(ValueTask<>) || definition == typeof(ActionResult<>))
            {
                return UnwrapReturnType(returnType.GetGenericArguments()[0]);
            }
        }

        // A bare IActionResult carries no type information.
        return typeof(IActionResult).IsAssignableFrom(returnType) ? null : returnType;
    }

    /// <summary>
    /// The suffix a route's version gives an operation identifier, such as <c>V2</c>; empty for <c>v1</c> or
    /// no version.
    /// </summary>
    internal static string OperationIdSuffix(string? route)
    {
        if (route is null || VersionSegment.Match(route) is not { Success: true } match)
        {
            return string.Empty;
        }

        var version = match.Groups[1].Value;

        return version == FirstVersion
            ? string.Empty
            : char.ToUpperInvariant(version[0]) + version[1..];
    }

    internal static string CamelCase(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
