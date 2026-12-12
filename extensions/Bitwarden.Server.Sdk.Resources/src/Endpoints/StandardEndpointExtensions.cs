using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Holds a group's minimal-API endpoints to the platform's standards.
/// </summary>
/// <remarks>
/// <para>
/// One call per group, and the handlers keep their one attribute each:
/// </para>
/// <code>
/// public static void Map(IEndpointRouteBuilder endpoints)
/// {
///     var users = endpoints.MapGroup("api/v1/users").WithStandards();
///     users.MapPost("", CreateUser);
///     users.MapGet("{id}", GetUser);
/// }
///
/// [StandardCreate]
/// public static async Task&lt;ResourceDocument&lt;User&gt;&gt; CreateUser(
///     ResourceDocument&lt;User&gt; request, ICreateUserCommand createUser, CancellationToken cancellationToken)
///     => CreateResponse(await createUser.CreateAsync(request.Data, cancellationToken));
/// </code>
/// <para>
/// What the attribute would derive on an ASP.NET MVC controller action it derives here: the
/// operation identifier, the documented response, the status code, the settled authorization and
/// the checks on the declarations that depend on it. A request is bound and validated before the
/// handler runs, and refused in the words such a controller uses, so a caller sees the same
/// answers either way. The verb and route are restated in the <c>Map</c> line, and
/// the service refuses to start when they disagree with the attribute.
/// </para>
/// <para>
/// An <see cref="AuthorizationAttribute"/>, <c>[SelfHostedOnly]</c> or <c>[RequireFeature]</c> on
/// the class declaring the handlers applies to every handler in it.
/// </para>
/// </remarks>
public static class StandardEndpointExtensions
{
    /// <summary>
    /// Applies the standards to every endpoint the builder maps.
    /// </summary>
    /// <typeparam name="TBuilder">A group, or a single endpoint.</typeparam>
    /// <param name="builder">The group or endpoint.</param>
    /// <returns>The builder, for chaining.</returns>
    public static TBuilder WithStandards<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        // The standard filter validates the request in a controller's words and honours
        // [AcceptsInvalidRequests], so the framework's own validation filter, which a host calling
        // AddValidation puts ahead of it, is turned off here.
        builder.DisableValidation();
        builder.AddEndpointFilterFactory(StandardEndpointFilter.Create);
        builder.Finally(StandardEndpointConvention.Apply);

        return builder;
    }

    /// <summary>
    /// Refuses to start a service whose endpoints break a rule the whole surface must keep, naming every one.
    /// </summary>
    /// <remarks>
    /// Call it once every endpoint is mapped. Reading the endpoints builds them, which runs every convention and
    /// filter factory, so what they found is reported here too. Only the endpoints <paramref name="endpoints"/> holds
    /// are checked: given an application, every endpoint it maps; given a branch's own route builder, that branch's.
    /// A route group is refused: its own builder reads its endpoints without the group's conventions.
    /// </remarks>
    /// <param name="endpoints">The application or a branch's route builder, with every endpoint mapped.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="endpoints"/> is a route group, or an endpoint breaks a rule.
    /// </exception>
    public static void RequireStandards(this IEndpointRouteBuilder endpoints) => StandardEndpointCheck.Require(endpoints);
}
