using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Normalizes the <c>string</c> route, query and header values a handler receives.
/// </summary>
/// <remarks>
/// Must give the values an ASP.NET Core MVC controller's binder gives. The framework passes a blank value as sent, and
/// joins a query value sent more than once.
/// </remarks>
internal static class BlankValues
{
    /// <summary>
    /// Sets each <c>string</c> argument to the first value sent, or to its default or null when that value is blank,
    /// and each blank element of a <c>string</c> array to null.
    /// </summary>
    /// <param name="context">The handler's arguments.</param>
    /// <param name="parameters">The handler's parameters.</param>
    /// <param name="acceptsInvalid">
    /// Whether the handler answers invalid requests itself. If so, a blank required value is left as sent.
    /// </param>
    public static void BindAsNone(EndpointFilterInvocationContext context, IReadOnlyList<RequestParameter> parameters, bool acceptsInvalid)
    {
        foreach (var parameter in parameters)
        {
            if (parameter.Kind != ParameterKind.Simple || parameter.Index >= context.Arguments.Count)
            {
                continue;
            }

            if (parameter.Info.ParameterType == typeof(string))
            {
                var (values, _) = RequestRefusal.Read(context.HttpContext, parameter);

                // The request delegate generator passes null for a string that was not sent, even when it has a default.
                if (values.Count == 0)
                {
                    if (context.Arguments[parameter.Index] is null && parameter.Info.HasDefaultValue)
                    {
                        context.Arguments[parameter.Index] = parameter.Info.DefaultValue;
                    }

                    continue;
                }

                object? value = values[0];
                if (string.IsNullOrWhiteSpace(values[0]) && !(acceptsInvalid && parameter.Required))
                {
                    value = parameter.Info.HasDefaultValue ? parameter.Info.DefaultValue : null;
                }

                context.Arguments[parameter.Index] = value;
            }
            else if (context.Arguments[parameter.Index] is string?[] elements && elements.Any(string.IsNullOrWhiteSpace))
            {
                context.Arguments[parameter.Index] = elements.Select(element => string.IsNullOrWhiteSpace(element) ? null : element).ToArray();
            }
        }
    }
}
