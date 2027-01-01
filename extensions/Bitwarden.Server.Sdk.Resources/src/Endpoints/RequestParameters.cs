using System.ComponentModel;
using System.Globalization;
using System.IO.Pipelines;
using System.Reflection;
using System.Security.Claims;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Classifies a handler's parameters by where each is read from.
/// </summary>
internal static class RequestParameters
{
    /// <summary>
    /// Classifies every parameter of a handler, reporting each one that cannot be bound and validated.
    /// </summary>
    /// <param name="method">The handler.</param>
    /// <param name="services">The application's services.</param>
    /// <param name="problems">The list problems are added to.</param>
    public static IReadOnlyList<RequestParameter> For(MethodInfo method, IServiceProvider services, ICollection<string> problems)
    {
        var isService = services.GetService<IServiceProviderIsService>();
        var parameters = method.GetParameters();
        var classified = new List<RequestParameter>(parameters.Length);

        foreach (var parameter in parameters)
        {
            if (Classify(parameter, isService) is { } requestParameter)
            {
                classified.Add(requestParameter);
            }
            else
            {
                problems.Add(
                    $"'{StandardEndpointConvention.NameOf(method)}' takes '{parameter.Name}' as a "
                    + $"{parameter.ParameterType.Name}, which the platform cannot bind and validate. A handler takes "
                    + "route, query and header values of simple types, a resource document, a JSON body, the "
                    + "platform's query types, and its dependencies.");
            }
        }

        return classified;
    }

    /// <summary>
    /// Whether a value converts to the type by its converter in the invariant culture, as MVC converts it.
    /// </summary>
    public static bool Converts(Type type, string value)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        if (underlying == typeof(string))
        {
            return true;
        }

        try
        {
            return TypeDescriptor.GetConverter(underlying).ConvertFromString(null, CultureInfo.InvariantCulture, value) is not null;
        }
        // The numeric converters throw an ArgumentException, and the TimeSpan and Guid ones an OverflowException.
        catch (Exception exception) when (exception is FormatException or OverflowException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a converted value is not an enumeration's: neither one of its members nor a combination of its flags.
    /// </summary>
    public static bool IsUndefinedEnum(object? value) =>
        value is Enum member
        && !Enum.IsDefined(member.GetType(), member)
        && (!member.GetType().IsDefined(typeof(FlagsAttribute), inherit: false)
            || member.ToString() == member.ToString("D"));

    /// <summary>
    /// Whether the type is one of the platform's query types: <c>filter[…]</c>, <c>sort</c>,
    /// <c>fields</c> and the page parameters.
    /// </summary>
    internal static bool IsQueryType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        return underlying == typeof(Sort)
            || underlying == typeof(PageNumber)
            || underlying == typeof(PageSize)
            || underlying == typeof(PageAfter)
            || (underlying.IsGenericType
                && (underlying.GetGenericTypeDefinition() == typeof(Filter<>)
                    || underlying.GetGenericTypeDefinition() == typeof(Fields<>)));
    }

    /// <summary>
    /// Binds one of the platform's query types, throwing what its <c>BindAsync</c> throws.
    /// </summary>
    internal static object? BindQueryType(ParameterInfo parameter, HttpRequest request)
    {
        var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;

        if (type == typeof(Sort))
        {
            return SortBinding.Bind(
                request.Query,
                parameter.Member is MethodInfo method ? SortableFields.ResourceOf(method.ReturnType) : null);
        }

        if (type == typeof(PageNumber) || type == typeof(PageSize) || type == typeof(PageAfter))
        {
            return PageBinding.Bind(type, request.Query, parameter);
        }

        return type.GetGenericTypeDefinition() == typeof(Filter<>)
            ? FilterBinding.Bind(type, parameter.Name ?? string.Empty, request.Query)
            : FieldsBinding.Bind(type, request.Query);
    }

    /// <summary>
    /// Whether the type, or the type a <see cref="Nullable{T}"/> wraps, has a <c>BindAsync</c> the framework calls.
    /// </summary>
    internal static bool BindsItself(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        return underlying.GetMethod("BindAsync", BindingFlags.Public | BindingFlags.Static, [typeof(HttpContext), typeof(ParameterInfo)]) is not null
            || underlying.GetMethod("BindAsync", BindingFlags.Public | BindingFlags.Static, [typeof(HttpContext)]) is not null;
    }

    /// <summary>
    /// Whether a route, query or header value may be of the type.
    /// </summary>
    internal static bool IsSimple(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        return underlying.IsPrimitive
            || underlying.IsEnum
            || underlying == typeof(string)
            || underlying == typeof(Guid)
            || underlying == typeof(decimal)
            || underlying == typeof(DateTime)
            || underlying == typeof(DateTimeOffset)
            || underlying == typeof(DateOnly)
            || underlying == typeof(TimeOnly)
            || underlying == typeof(TimeSpan);
    }

    private static RequestParameter? Classify(ParameterInfo parameter, IServiceProviderIsService? isService)
    {
        var index = parameter.Position;
        var type = parameter.ParameterType;
        var name = parameter.Name ?? string.Empty;
        var attributes = parameter.GetCustomAttributes(inherit: true);

        RequestParameter Make(ParameterKind kind, string modelName, ValuePlace place = ValuePlace.RouteOrQuery, bool required = false) =>
            new(index, parameter, kind, modelName, place, required);

        if (IsFramework(type)
            || attributes.OfType<IFromServiceMetadata>().Any()
            || attributes.OfType<FromKeyedServicesAttribute>().Any())
        {
            return Make(ParameterKind.Ignored, name);
        }

        if (attributes.OfType<AsParametersAttribute>().Any()
            || (attributes.OfType<IFromFormMetadata>().Any() && !IsSimple(type) && !IsForm(type)))
        {
            return Make(ParameterKind.Model, name, required: !IsNullable(parameter));
        }

        if (attributes.OfType<IFromFormMetadata>().Any() || IsForm(type))
        {
            return null;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ResourceDocument<>))
        {
            return Make(ParameterKind.Document, name, required: !IsNullable(parameter));
        }

        if (BindsItself(type))
        {
            return Make(ParameterKind.Bound, name, required: !IsNullable(parameter) && !parameter.HasDefaultValue);
        }

        if (attributes.OfType<IFromBodyMetadata>().FirstOrDefault() is { } body)
        {
            return Make(ParameterKind.Body, name, required: !body.AllowEmpty && !IsNullable(parameter) && !parameter.HasDefaultValue);
        }

        var header = attributes.OfType<IFromHeaderMetadata>().FirstOrDefault();
        var query = attributes.OfType<IFromQueryMetadata>().FirstOrDefault();
        var route = attributes.OfType<IFromRouteMetadata>().FirstOrDefault();

        if (IsSimple(type) || (type.IsArray && IsSimple(type.GetElementType()!)))
        {
            var place = header is not null ? ValuePlace.Header
                : query is not null ? ValuePlace.Query
                : route is not null ? ValuePlace.Route
                : ValuePlace.RouteOrQuery;
            var modelName = header?.Name ?? query?.Name ?? route?.Name ?? name;

            return Make(ParameterKind.Simple, modelName, place, required: !IsNullable(parameter) && !parameter.HasDefaultValue && !type.IsArray);
        }

        if (header is not null || query is not null || route is not null)
        {
            return null;
        }

        if (isService?.IsService(type) == true)
        {
            return Make(ParameterKind.Ignored, name);
        }

        // The framework binds such a type from the route or query, never from the body.
        if (ParsesFromText(type))
        {
            return null;
        }

        return Make(ParameterKind.Body, name, required: !IsNullable(parameter));
    }

    /// <summary>
    /// Whether the framework binds the type by parsing a route or query value's text.
    /// </summary>
    private static bool ParsesFromText(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        var parsed = underlying.MakeByRefType();

        return underlying == typeof(Uri)
            || underlying.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static, [typeof(string), parsed]) is not null
            || underlying.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(IFormatProvider), parsed]) is not null;
    }

    /// <summary>
    /// Whether the framework supplies a value of the type from the request itself.
    /// </summary>
    private static bool IsFramework(Type type) =>
        type == typeof(CancellationToken)
        || type == typeof(HttpContext)
        || type == typeof(HttpRequest)
        || type == typeof(HttpResponse)
        || type == typeof(ClaimsPrincipal)
        || type == typeof(Stream)
        || type == typeof(PipeReader);

    /// <summary>
    /// Whether the framework reads the type from a form without <c>[FromForm]</c>.
    /// </summary>
    private static bool IsForm(Type type) =>
        type == typeof(IFormFile)
        || type == typeof(IFormFileCollection)
        || type == typeof(IFormCollection);

    /// <summary>
    /// Whether the parameter is declared nullable, or is a reference type with unknown nullability.
    /// </summary>
    private static bool IsNullable(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;

        if (type.IsValueType)
        {
            return Nullable.GetUnderlyingType(type) is not null;
        }

        return new NullabilityInfoContext().Create(parameter).ReadState != NullabilityState.NotNull;
    }
}
