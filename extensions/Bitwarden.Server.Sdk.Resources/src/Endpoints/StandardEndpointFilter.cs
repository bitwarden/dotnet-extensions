using System.Reflection;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// The endpoint filter that validates a standard endpoint's request, runs its checks and shapes its response.
/// </summary>
/// <remarks>
/// Must refuse a request as an ASP.NET Core MVC controller does, with the same statuses and messages.
/// </remarks>
internal static class StandardEndpointFilter
{
    /// <summary>
    /// Builds the filter for a handler, reporting each problem found in its declaration.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A problem is found and no <see cref="StandardEndpointProblems"/> is registered.
    /// </exception>
    public static EndpointFilterDelegate Create(EndpointFilterFactoryContext factory, EndpointFilterDelegate next)
    {
        var method = factory.MethodInfo;
        var services = factory.ApplicationServices;
        var problems = services.GetService<StandardEndpointProblems>();
        var found = new List<string>();

        var parameters = RequestParameters.For(method, services, found);
        var standard = StandardEndpointConvention.OperationOf(method);
        var responseType = StandardEndpointConvention.ResponseType(method.ReturnType);
        var status = standard?.SuccessStatus(returnsValue: responseType is not null);
        var declaring = method.DeclaringType;

        var selfHostedOnly = Declares(method, typeof(SelfHostedOnlyAttribute));
        var notSelfHostedOnly = Declares(method, typeof(NotSelfHostedOnlyAttribute));
        var namesOrganization = method.IsDefined(typeof(NamesOrganizationAttribute), inherit: true);
        var namesProvider = method.IsDefined(typeof(NamesProviderAttribute), inherit: true);
        (Atomicity Supports, Targeting Targeting)? bulk = BulkChecks.ChecksFilter(standard)
            ? BulkChecks.Declared([standard])
            : null;

        // MVC runs filters in this order: global, then the class's, then the handler's.
        var extensions = services.GetServices<IStandardEndpointFilterProvider>()
            .Select(provider => provider.For(method, found))
            .OfType<IEndpointFilter>()
            .Concat((declaring?.GetCustomAttributes(inherit: true) ?? []).OfType<IEndpointFilter>())
            .Concat(method.GetCustomAttributes(inherit: true).OfType<IEndpointFilter>())
            .ToArray();
        var acceptsInvalid = RequestBodyCheck.AcceptsInvalid(method);

        foreach (var problem in found)
        {
            if (problems is null)
            {
                throw new InvalidOperationException(problem);
            }

            problems.Add(method, problem);
        }

        if (found.Count > 0)
        {
            return _ => throw new InvalidOperationException(string.Join(' ', found));
        }

        // Wrapped from the last to the first, so the first extension runs first.
        var inner = next;
        foreach (var extension in extensions.Reverse())
        {
            var following = inner;
            inner = context => extension.InvokeAsync(context, following);
        }

        return async context =>
        {
            var http = context.HttpContext;

            foreach (var parameter in parameters.Where(parameter => parameter.Kind == ParameterKind.Model))
            {
                // The framework passes null for a form model when no field was sent, where MVC passes an empty one.
                if (parameter.Info.IsDefined(typeof(FromFormAttribute), inherit: true)
                    && context.Arguments.Count > parameter.Index)
                {
                    var model = context.Arguments[parameter.Index] ??= RequestRefusal.EmptyModel(parameter.Underlying);

                    RequestRefusal.FillFromForm(http, parameter, model);
                }
            }

            BlankValues.BindAsNone(context, parameters, acceptsInvalid);

            if (!acceptsInvalid && Refusal(context, parameters) is { } refused)
            {
                return refused;
            }

            if (namesOrganization || namesProvider)
            {
                NoteNamedOwner(context, namesOrganization, namesProvider);
            }

            if (selfHostedOnly || notSelfHostedOnly)
            {
                var selfHosted = http.RequestServices.GetRequiredService<IBitwardenEnvironment>().SelfHosted;

                if (selfHostedOnly && !selfHosted)
                {
                    throw new InvalidRequestException("Only allowed when self hosted.");
                }

                if (notSelfHostedOnly && selfHosted)
                {
                    throw new InvalidRequestException("Only allowed when not self hosted.");
                }
            }

            if (bulk is { } declared)
            {
                foreach (var argument in context.Arguments)
                {
                    BulkChecks.Check(argument, declared.Supports, declared.Targeting, http.Request.Query);
                }
            }

            var result = await inner(context);

            // The framework writes a returned string as text/plain.
            if (result is string text)
            {
                result = Results.Json(text);
            }

            if (result is null or EmptyHttpResult)
            {
                return Nothing(http.Response);
            }

            return status is { } succeeded ? Succeeded(http, result, succeeded) : result;
        };
    }

    /// <summary>
    /// Applies the operation's success status, links and <c>Location</c> to the handler's result.
    /// </summary>
    internal static object Succeeded(HttpContext http, object result, int status)
    {
        // An IResult sets its own status when it is written.
        if (result is IResult)
        {
            return result;
        }

        if (result is IDeferredLinks deferred)
        {
            result = deferred.WithLinks(http.Request);
        }

        // Any other status was set by the handler.
        if (http.Response.StatusCode == StatusCodes.Status200OK)
        {
            http.Response.StatusCode = status;
        }

        if (http.Response.StatusCode == StatusCodes.Status201Created)
        {
            if (result is ISingleResourceDocument { Location: { Length: > 0 } location })
            {
                http.Response.Headers.Location = location;
            }
            else if (!http.Response.Headers.ContainsKey(HeaderNames.Location)
                && result is ISingleResourceDocument { Resource.Id: { Length: > 0 } id })
            {
                http.Response.Headers.Location =
                    $"{http.Request.PathBase.Add(http.Request.Path).ToUriComponent().TrimEnd('/')}/{Uri.EscapeDataString(id)}";
            }
        }

        return result;
    }

    /// <summary>
    /// The answer when the handler returned nothing or never ran: <c>204</c>, unless the response already has a status.
    /// </summary>
    private static IResult Nothing(HttpResponse response) =>
        !response.HasStarted && response.StatusCode == StatusCodes.Status200OK ? Results.NoContent() : Results.Empty;

    /// <summary>
    /// The answer to a request that failed binding or validation, or null when it passed.
    /// </summary>
    private static object? Refusal(EndpointFilterInvocationContext context, IReadOnlyList<RequestParameter> parameters)
    {
        var http = context.HttpContext;

        if (http.Items.TryGetValue(ResourceDocumentReading.FailureKey, out var stored) && stored is DocumentFailure document)
        {
            return RequestRefusal.Errors(document.StatusCode, document.Errors);
        }

        // The framework sets a 400 when it cannot bind a request, and still runs the endpoint's filters.
        var bindingFailed = http.Response.StatusCode == StatusCodes.Status400BadRequest;
        var errors = new List<ModelError>();
        var sources = new Dictionary<string, ErrorSource>(StringComparer.OrdinalIgnoreCase);

        foreach (var parameter in parameters)
        {
            var argument = parameter.Index < context.Arguments.Count ? context.Arguments[parameter.Index] : null;

            switch (parameter.Kind)
            {
                // Checked even when the framework bound it: MVC refuses some values the framework accepts, such as an
                // empty one for a bool with a default.
                case ParameterKind.Simple:
                    RequestRefusal.CheckSimple(http, parameter, errors, sources);
                    break;

                // MVC gives a parameter its own binder left unbound an empty key.
                case ParameterKind.Bound when argument is null && parameter.Required:
                    errors.Add(new ModelError(string.Empty, RequestRefusal.Required(parameter.DisplayName)));
                    break;

                case ParameterKind.Body when argument is null && parameter.Required:
                    errors.Add(new ModelError(parameter.ModelName, RequestRefusal.Required(parameter.DisplayName)));
                    break;

                case ParameterKind.Bound:
                case ParameterKind.Body when argument is null:
                    ModelValidation.ValidateParameter(parameter, argument, string.Empty, http.RequestServices, errors);
                    break;

                // MVC runs a parameter's own validation attributes only once its members are valid.
                case ParameterKind.Document when argument is ISingleResourceDocument single:
                    var errorsBefore = errors.Count;

                    if (single.Resource is { } resource)
                    {
                        ModelValidation.Validate(resource, nameof(ResourceDocument<Resource>.Data), http.RequestServices, errors);
                    }

                    if (errors.Count == errorsBefore)
                    {
                        ModelValidation.ValidateParameter(parameter, argument, string.Empty, http.RequestServices, errors);
                    }

                    break;

                case ParameterKind.Body:
                    ModelValidation.Validate(argument, string.Empty, http.RequestServices, errors, parameter);
                    break;

                case ParameterKind.Model:
                    var membersBefore = errors.Count;
                    RequestRefusal.CheckMembers(http, parameter, errors);

                    if (argument is not null && errors.Count == membersBefore)
                    {
                        ModelValidation.ValidateBound(argument, http.RequestServices, errors, parameter);
                    }

                    break;
            }
        }

        if (errors.Count > 0)
        {
            return RequestRefusal.Unprocessable(errors, sources, parameters);
        }

        if (bindingFailed)
        {
            // The handler must not run on arguments the framework could not bind. The status-code writer gives the
            // result the standard error document.
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        }

        return null;
    }

    /// <summary>
    /// Records the organization or provider the request's body names in <see cref="RequestNamedOwners"/>, where the
    /// named-owner check reads it.
    /// </summary>
    private static void NoteNamedOwner(EndpointFilterInvocationContext context, bool organization, bool provider)
    {
        if (organization && context.Arguments.OfType<INamesOrganization>().FirstOrDefault() is { } named)
        {
            RequestNamedOwners.NoteOrganization(context.HttpContext, named.OrganizationId);
        }

        if (provider && context.Arguments.OfType<INamesProvider>().FirstOrDefault() is { } namedProvider)
        {
            RequestNamedOwners.NoteProvider(context.HttpContext, namedProvider.ProviderId);
        }
    }

    /// <summary>
    /// Whether the handler or its class carries the attribute.
    /// </summary>
    internal static bool Declares(MethodInfo method, Type attribute) =>
        method.IsDefined(attribute, inherit: true)
        || method.DeclaringType?.IsDefined(attribute, inherit: true) == true;
}
