using System.Net.Mime;
using System.Reflection;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Configures an endpoint mapped with <c>StandardEndpointExtensions.WithStandards{TBuilder}</c>: its OpenAPI metadata,
/// success status, authorization and body check.
/// </summary>
internal static class StandardEndpointConvention
{
    /// <summary>
    /// Configures the endpoint, reporting a declaration it refuses to <see cref="StandardEndpointProblems"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A declaration is refused and no <see cref="StandardEndpointProblems"/> is registered.
    /// </exception>
    public static void Apply(EndpointBuilder endpoint)
    {
        if (endpoint.Metadata.OfType<MethodInfo>().LastOrDefault() is not { } method)
        {
            return;
        }

        var services = endpoint.ApplicationServices;
        var problems = services.GetService<StandardEndpointProblems>();
        var name = NameOf(method);

        try
        {
            Configure(endpoint, method, name, services);
        }
        catch (InvalidOperationException refused) when (problems is not null)
        {
            problems.Add(method, refused.Message);
        }
    }

    /// <summary>
    /// The name error messages give an operation: its class and method.
    /// </summary>
    public static string NameOf(MethodInfo method) => $"{method.DeclaringType?.Name}.{method.Name}";

    /// <summary>
    /// The type sent to the caller, or null when none is known.
    /// </summary>
    internal static Type? ResponseType(Type returnType)
    {
        var unwrapped = StandardOperationShape.UnwrapReturnType(returnType);

        // An IResult carries no type information.
        return unwrapped is not null && typeof(IResult).IsAssignableFrom(unwrapped) ? null : unwrapped;
    }

    private static void Configure(EndpointBuilder endpoint, MethodInfo method, string name, IServiceProvider services)
    {
        endpoint.Metadata.Add(StandardEndpointMetadata.Instance);

        // The last metadata of a type wins, so the class's go first and a handler's own override them.
        if (method.DeclaringType is { } declaring)
        {
            var inherited = declaring.GetCustomAttributes(inherit: true)
                .Where(attribute => attribute.GetType().Namespace != "System.Runtime.CompilerServices")
                .ToArray();

            // The authorization middleware would skip the requirement settled below for every operation in the class.
            if (inherited.OfType<IAllowAnonymous>().Any())
            {
                throw new InvalidOperationException(
                    $"'{name}' is in a class marked [AllowAnonymous], which would open every operation in it. "
                    + "Declare [Authorization(Anonymous = true)] on each operation that is open to anybody.");
            }

            for (var attributeIndex = inherited.Length - 1; attributeIndex >= 0; attributeIndex--)
            {
                endpoint.Metadata.Insert(0, inherited[attributeIndex]);
            }
        }

        var standard = method.GetCustomAttributes(inherit: true).OfType<IStandardOperation>().FirstOrDefault();
        var route = (endpoint as RouteEndpointBuilder)?.RoutePattern.RawText;

        if (standard is not null)
        {
            NameOperation(endpoint, method, route);
            DocumentResponse(endpoint, method, standard);
        }
        else
        {
            // The framework documents a returned string as text/plain, but it is written as JSON.
            foreach (var inferred in endpoint.Metadata.OfType<ProducesResponseTypeMetadata>()
                .Where(metadata => metadata.ContentTypes.Contains("text/plain")).ToList())
            {
                endpoint.Metadata.Remove(inferred);
                endpoint.Metadata.Add(new ProducesResponseTypeMetadata(
                    inferred.StatusCode, inferred.Type, [MediaTypeNames.Application.Json]));
            }
        }

        Authorize(endpoint, method, standard, services);

        if (method.GetParameters().Any(parameter => parameter.ParameterType == typeof(CurrentUser))
            && OperationAuthorization.SettledIn(endpoint.Metadata) is not [{ User: ContextRequirement.Required, Anonymous: false }])
        {
            throw new InvalidOperationException(
                $"'{name}' takes the {nameof(CurrentUser)}, so it must require one: declare User = ContextRequirement.Required "
                + "on it or its class.");
        }

        if (method.GetCustomAttribute<AnyScopeAttribute>() is { } anyScope)
        {
            OperationAuthorization.ApplyAnyScope(name, anyScope, endpoint.Metadata);
        }

        var organization = method.IsDefined(typeof(NamesOrganizationAttribute), inherit: true);
        var provider = method.IsDefined(typeof(NamesProviderAttribute), inherit: true);

        // Services below the product layer take both from the service calling them.
        if ((organization || provider) && services.GetService<IServiceIdentity>()?.IsProductService == true)
        {
            OperationAuthorization.CheckNamesOwner(
                name,
                organization,
                provider,
                (endpoint as RouteEndpointBuilder)?.RoutePattern.Parameters.Select(parameter => parameter.Name) ?? [],
                method.GetParameters().Select(parameter => parameter.ParameterType),
                endpoint.Metadata);
        }

        if (method.IsDefined(typeof(AcceptsSendCredentialAttribute), inherit: true))
        {
            OperationAuthorization.CheckAcceptsSendCredential(name, endpoint.Metadata);
        }

        if (method.IsDefined(typeof(CreatesOrganizationAttribute), inherit: true))
        {
            OperationAuthorization.CheckCreatesOrganization(name, endpoint.Metadata);
        }

        // The framework requires an antiforgery token on a form-bound endpoint, which an API's callers do not have.
        if (method.GetParameters().Any(parameter => parameter.IsDefined(typeof(FromFormAttribute), inherit: true)))
        {
            endpoint.Metadata.Add(new RequireAntiforgeryTokenAttribute(required: false));
        }

        // Must run last: it reads the endpoint's finished metadata and wraps its request delegate.
        RequestBodyCheck.Apply(endpoint, method, services);
    }

    /// <summary>
    /// Gives the endpoint an operation identifier, such as <c>createUserV2</c> for <c>CreateUser</c> on
    /// <c>api/v2/users</c>, unless it declares one.
    /// </summary>
    private static void NameOperation(EndpointBuilder endpoint, MethodInfo method, string? route)
    {
        if (endpoint.Metadata.OfType<IEndpointNameMetadata>().Any())
        {
            return;
        }

        endpoint.Metadata.Add(new EndpointNameMetadata(
            StandardOperationShape.CamelCase(method.Name)
            + StandardOperationShape.OperationIdSuffix(route)));
    }

    /// <summary>
    /// Documents the success response from the handler's return type, replacing the one the framework infers,
    /// unless the handler declares a response.
    /// </summary>
    private static void DocumentResponse(EndpointBuilder endpoint, MethodInfo method, IStandardOperation standard)
    {
        var responseType = ResponseType(method.ReturnType);
        var status = standard.SuccessStatus(returnsValue: responseType is not null);

        // [ProducesResponseType] implements only MVC's IApiResponseMetadataProvider.
        if (method.GetCustomAttributes(inherit: true)
            .Any(attribute => attribute is IProducesResponseTypeMetadata or IApiResponseMetadataProvider))
        {
            return;
        }

        foreach (var inferred in endpoint.Metadata.OfType<ProducesResponseTypeMetadata>().ToList())
        {
            endpoint.Metadata.Remove(inferred);
        }

        endpoint.Metadata.Add(responseType is null
            ? new ProducesResponseTypeMetadata(status, typeof(void))
            : new ProducesResponseTypeMetadata(status, responseType, [MediaTypeNames.Application.Json]));
    }

    /// <summary>
    /// Applies the authorization declared by the service, the handler's class and the handler.
    /// </summary>
    private static void Authorize(
        EndpointBuilder endpoint,
        MethodInfo method,
        IStandardOperation? standard,
        IServiceProvider services)
    {
        var defaults = services.GetService<AuthorizationDefaults>() ?? new AuthorizationDefaults();

        // An endpoint with no verbs answers every verb, so it counts as a write.
        var reads = standard?.IsRead
            ?? (endpoint.Metadata.OfType<IHttpMethodMetadata>().LastOrDefault()?.HttpMethods is { Count: > 0 } verbs
                && verbs.All(verb => string.Equals(verb, HttpMethods.Get, StringComparison.OrdinalIgnoreCase)));

        OperationAuthorization.Apply(endpoint.Metadata, OperationAuthorization.Settle(
            method.GetCustomAttribute<AuthorizationAttribute>(inherit: true),
            method.DeclaringType?.GetCustomAttribute<AuthorizationAttribute>(inherit: true),
            defaults,
            reads));
    }
}
