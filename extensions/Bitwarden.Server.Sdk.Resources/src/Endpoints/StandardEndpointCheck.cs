using System.Reflection;
using System.Text.RegularExpressions;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Checks a service's endpoints at startup, and refuses to start it when any breaks a standard.
/// </summary>
internal static class StandardEndpointCheck
{
    private const string AttributeSuffix = "Attribute";

    private static readonly Regex Constraint = new(@"\{(\*{0,2})([^}:=?]+)[^}]*\}", RegexOptions.Compiled);

    /// <summary>
    /// Refuses endpoints that break a standard, naming every problem.
    /// </summary>
    /// <exception cref="InvalidOperationException">The builder is a route group, or an endpoint breaks a standard.</exception>
    public static void Require(IEndpointRouteBuilder app)
    {
        // A group's data sources build its endpoints without the group's conventions, whose problems would be missed.
        if (app is RouteGroupBuilder)
        {
            throw new InvalidOperationException(
                "RequireStandards was called on a route group, whose endpoints it would read without the group's "
                + "conventions. Call it on the application, or on a branch's endpoint route builder.");
        }

        var endpoints = app.DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();

        // Route builders that share a service provider share StandardEndpointProblems, so keep only this one's handlers.
        var handlers = endpoints.Select(endpoint => endpoint.Metadata.GetMetadata<MethodInfo>()).OfType<MethodInfo>().ToHashSet();
        var problems = new List<string>(app.ServiceProvider.GetRequiredService<StandardEndpointProblems>().Of(handlers));
        var named = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var endpoint in endpoints)
        {
            var metadata = endpoint.Metadata;
            var route = endpoint.RoutePattern.RawText ?? string.Empty;
            var method = metadata.GetMetadata<MethodInfo>();
            var standardized = metadata.GetMetadata<StandardEndpointMetadata>() is not null;
            var excluded = metadata.GetMetadata<IExcludeFromDescriptionMetadata>()?.ExcludeFromDescription == true;
            var here = method is null ? route : StandardEndpointConvention.NameOf(method);

            if (metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName is { } name
                && !excluded)
            {
                var mapped = $"'{here}' at '/{route.Trim('/')}'";

                if (!named.TryAdd(name, mapped))
                {
                    problems.Add(
                        $"{named[name]} and {mapped} would both be published as '{name}', and an operation identifier "
                        + "must be unique across the service.");
                }
            }

            if (method is null)
            {
                if (standardized)
                {
                    problems.Add(StandardEndpointConvention.WithoutHandler(route));
                }
                else if (metadata.GetMetadata<SelfHostedOnlyAttribute>() is not null
                    || metadata.GetMetadata<NotSelfHostedOnlyAttribute>() is not null)
                {
                    problems.Add(HostLimited(here));
                }

                continue;
            }

            Unchecked(method, standardized, problems);

            if (!standardized)
            {
                if (StandardEndpointFilter.Declares(method, typeof(SelfHostedOnlyAttribute))
                    || StandardEndpointFilter.Declares(method, typeof(NotSelfHostedOnlyAttribute)))
                {
                    problems.Add(HostLimited(here));
                }

                continue;
            }

            if (excluded)
            {
                problems.Add($"'{here}' answers requests but is not in the OpenAPI document, and every API a service exposes is published.");
            }

            if (StandardEndpointConvention.OperationOf(method) is HttpMethodAttribute standard)
            {
                var verbs = metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];

                if (!verbs.OrderBy(verb => verb).SequenceEqual(standard.HttpMethods.OrderBy(verb => verb), StringComparer.OrdinalIgnoreCase))
                {
                    problems.Add(
                        $"'{here}' is [{AttributeName(standard)}], which is {string.Join(", ", standard.HttpMethods)}, "
                        + $"but is mapped with {(verbs.Count == 0 ? "every verb" : string.Join(", ", verbs))}.");
                }

                if (!Matches(route, standard.Template))
                {
                    problems.Add(
                        $"'{here}' is [{AttributeName(standard)}] at '{standard.Template}', but is mapped at '/{route.Trim('/')}'.");
                }
            }
        }

        foreach (var check in app.ServiceProvider.GetServices<IStandardEndpointCheck>())
        {
            check.Check(endpoints, problems);
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "The service's endpoints do not meet the standards:" + string.Concat(problems.Select(problem => $"{System.Environment.NewLine}  - {problem}")));
        }
    }

    /// <summary>
    /// Adds a problem for each parameter whose filter expression would reach the handler without being checked against
    /// the resource's filterable fields.
    /// </summary>
    /// <param name="method">The handler.</param>
    /// <param name="standardized">Whether the handler's endpoint is mapped with <c>WithStandards</c>.</param>
    /// <param name="problems">The list problems are added to.</param>
    internal static void Unchecked(MethodInfo method, bool standardized, List<string> problems)
    {
        var checks = standardized
            && BulkChecks.ChecksFilter(StandardEndpointConvention.OperationOf(method));

        foreach (var parameter in method.GetParameters())
        {
            var type = parameter.ParameterType;

            if (parameter.IsDefined(typeof(AsParametersAttribute), inherit: true))
            {
                problems.AddRange(MemberTypes(Nullable.GetUnderlyingType(type) ?? type)
                    .Where(member => member == typeof(Query) || BulkBodies.Contains(member))
                    .Distinct()
                    .Select(member =>
                        $"'{StandardEndpointConvention.NameOf(method)}' takes '{parameter.Name}' with a {member.Name.Split('`')[0]} inside it, "
                        + "which would reach it without being checked. Take it as a parameter of its own."));

                continue;
            }

            var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : null;

            if (type == typeof(Query) || (BulkBodies.CarriesFilter(type) && !checks))
            {
                problems.Add(
                    $"'{StandardEndpointConvention.NameOf(method)}' takes '{parameter.Name}' as a "
                    + $"{(definition ?? type).Name.Split('`')[0]}, whose filter would reach it without being checked against "
                    + "the fields the resource marks filterable. Take a Search<T> on a [StandardSearch] operation, or a "
                    + "bulk request on the [StandardBulk...] operation it belongs to, in a group mapped WithStandards().");
            }
        }
    }

    private static string HostLimited(string handler) =>
        $"'{handler}' is limited to some hosts by [SelfHostedOnly] or [NotSelfHostedOnly], which has no effect on an "
        + "endpoint mapped without WithStandards().";

    /// <summary>
    /// The types of the members the framework binds on an <c>[AsParameters]</c> model.
    /// </summary>
    private static IEnumerable<Type> MemberTypes(Type model) =>
        model.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is { IsPublic: true })
            .Select(property => property.PropertyType)
            .Concat(model.GetConstructors().SelectMany(constructor => constructor.GetParameters()).Select(parameter => parameter.ParameterType));

    /// <summary>
    /// Whether an endpoint's full route ends with its attribute's, or equals it when the attribute's is absolute.
    /// Route constraints are not compared.
    /// </summary>
    internal static bool Matches(string route, string? template)
    {
        var mapped = Normalize(route);
        var declared = template ?? string.Empty;

        if (declared.StartsWith("~/", StringComparison.Ordinal) || declared.StartsWith('/'))
        {
            return mapped == Normalize(declared.TrimStart('~'));
        }

        declared = Normalize(declared);

        return declared.Length == 0
            || mapped == declared
            || mapped.EndsWith('/' + declared, StringComparison.Ordinal);
    }

    private static string Normalize(string route) =>
        Constraint.Replace(route.Trim().Trim('/'), match => $"{{{match.Groups[1].Value}{match.Groups[2].Value}}}");

    private static string AttributeName(HttpMethodAttribute attribute)
    {
        var name = attribute.GetType().Name;

        return name.EndsWith(AttributeSuffix, StringComparison.Ordinal) ? name[..^AttributeSuffix.Length] : name;
    }
}
