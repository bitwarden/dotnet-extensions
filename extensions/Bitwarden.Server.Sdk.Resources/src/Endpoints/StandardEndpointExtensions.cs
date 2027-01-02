using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Microsoft.AspNetCore.Builder;

/// <summary>
/// Applies the platform's standards to minimal-API endpoints and checks them at startup.
/// </summary>
public static class StandardEndpointExtensions
{
    /// <summary>
    /// Applies the standards to every endpoint the builder maps: authorization, request validation, status codes and
    /// OpenAPI metadata.
    /// </summary>
    /// <typeparam name="TBuilder">A group, or a single endpoint.</typeparam>
    /// <param name="builder">The group or endpoint.</param>
    /// <returns>The builder, for chaining.</returns>
    public static TBuilder WithStandards<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        // A host calling AddValidation puts the framework's validation filter ahead of the standard one, and it ignores
        // [AcceptsInvalidRequests].
        builder.DisableValidation();
        builder.AddEndpointFilterFactory(StandardEndpointFilter.Create);
        builder.Finally(StandardEndpointConvention.Apply);

        return builder;
    }

    /// <summary>
    /// Refuses to start a service when an endpoint breaks a standard, naming every problem.
    /// </summary>
    /// <remarks>
    /// Only the endpoints already mapped on <paramref name="endpoints"/> are checked.
    /// </remarks>
    /// <param name="endpoints">The application or a branch's route builder, with every endpoint mapped.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="endpoints"/> is a route group, or an endpoint breaks a rule.
    /// </exception>
    public static void RequireStandards(this IEndpointRouteBuilder endpoints) => StandardEndpointCheck.Require(endpoints);
}
