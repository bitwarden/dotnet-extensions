using System.Collections;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Finds what is wrong with a request's values and builds its refusal.
/// </summary>
/// <remarks>
/// Must match the messages, keys and order of an ASP.NET Core MVC controller's model state.
/// </remarks>
internal static class RequestRefusal
{
    /// <summary>
    /// The <c>422</c> for every failure found, in model state order.
    /// </summary>
    /// <param name="errors">The failures.</param>
    /// <param name="sources">The source of each key that names a route, query or header value.</param>
    /// <param name="parameters">The handler's parameters.</param>
    public static IResult Unprocessable(
        IReadOnlyList<ModelError> errors,
        IReadOnlyDictionary<string, ErrorSource> sources,
        IReadOnlyList<RequestParameter> parameters)
    {
        var plainData = parameters.Any(parameter => BulkBodies.HasPlainData(parameter.Underlying));

        return Errors(StatusCodes.Status422UnprocessableEntity, [.. ModelValidation.InModelStateOrder(errors)
            .Select(error => new Error
            {
                Status = StatusCodes.Status422UnprocessableEntity.ToString(),
                Code = ErrorCodes.InvalidValue,
                Title = ErrorTitles.InvalidValue,
                Detail = error.Message,
                Source = sources.TryGetValue(error.Key, out var source)
                    ? source
                    : new ErrorSource { Pointer = RequestPointer.For(error.Key, plainData) },
            })]);
    }

    /// <summary>
    /// Adds what is wrong with a route, query or header value: it is missing, does not convert, or fails the
    /// parameter's validation attributes.
    /// </summary>
    public static void CheckSimple(
        HttpContext http,
        RequestParameter parameter,
        List<ModelError> errors,
        Dictionary<string, ErrorSource> sources)
    {
        var (values, fromQuery) = Read(http, parameter);
        var source = fromQuery
            ? new ErrorSource { Parameter = parameter.ModelName }
            : new ErrorSource { Pointer = RequestPointer.For(parameter.ModelName) };

        if (values.Count == 0)
        {
            if (parameter.Required)
            {
                errors.Add(new ModelError(parameter.ModelName, Required(parameter.DisplayName)));
                sources[parameter.ModelName] = source;
            }

            // MVC validates a missing value, as null, only when it is [Required] or cannot be null.
            else if (parameter.Validators.Count > 0
                && (parameter.Validators.Any(validator => validator is RequiredAttribute)
                    || Nullable.GetUnderlyingType(parameter.Info.ParameterType) is null && parameter.Info.ParameterType.IsValueType))
            {
                Validate(http, parameter, value: null, errors, sources, source);
            }

            return;
        }

        var isArray = parameter.Info.ParameterType.IsArray;
        var declared = isArray ? parameter.Info.ParameterType.GetElementType()! : parameter.Info.ParameterType;
        var element = Nullable.GetUnderlyingType(declared) ?? declared;
        var bound = new List<object?>();
        var refused = false;

        // The framework cannot bind whitespace to a nullable value type, so it is refused here by name.
        var nullableValue = Nullable.GetUnderlyingType(declared) is not null;

        // MVC binds the first value sent for a single value, and names every one in its refusal.
        foreach (var value in isArray ? values : [values[0]])
        {
            var named = isArray || values.Count == 1 ? value : new StringValues([.. values]).ToString();

            if (nullableValue ? string.IsNullOrEmpty(value) : string.IsNullOrWhiteSpace(value))
            {
                if (declared.IsValueType && !nullableValue)
                {
                    errors.Add(new ModelError(parameter.ModelName, $"The value '{named}' is invalid."));
                    refused = true;
                    continue;
                }

                if (parameter.Required)
                {
                    errors.Add(new ModelError(parameter.ModelName, Required(parameter.DisplayName)));
                    sources[parameter.ModelName] = source;
                    return;
                }

                bound.Add(null);
                continue;
            }

            if (!RequestParameters.Converts(element, value))
            {
                errors.Add(new ModelError(parameter.ModelName, $"The value '{named}' is not valid."));
                refused = true;
                continue;
            }

            var converted = Convert(element, value);

            if (RequestParameters.IsUndefinedEnum(converted))
            {
                errors.Add(new ModelError(parameter.ModelName, $"The value '{named}' is invalid."));
                refused = true;
                continue;
            }

            bound.Add(converted);
        }

        if (refused)
        {
            sources[parameter.ModelName] = source;
            return;
        }

        if (parameter.Validators.Count == 0)
        {
            return;
        }

        if (isArray)
        {
            var array = Array.CreateInstance(declared, bound.Count);

            for (var valueIndex = 0; valueIndex < bound.Count; valueIndex++)
            {
                array.SetValue(bound[valueIndex], valueIndex);
            }

            Validate(http, parameter, array, errors, sources, source);
        }
        else
        {
            Validate(http, parameter, bound[0], errors, sources, source);
        }
    }

    /// <summary>
    /// Adds a failure for each member of a form or query model that does not convert, keyed by the name it is sent
    /// under.
    /// </summary>
    public static void CheckMembers(
        HttpContext http,
        RequestParameter parameter,
        List<ModelError> errors)
    {
        foreach (var property in SimpleMembers(parameter.Underlying))
        {
            var name = ModelValidation.BoundName(property);
            var raw = Sent(http, parameter, property, name).FirstOrDefault();

            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            var target = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

            if (!RequestParameters.Converts(target, raw))
            {
                errors.Add(new ModelError(name, $"The value '{raw}' is not valid for {property.Name}."));
            }
            else if (RequestParameters.IsUndefinedEnum(Convert(target, raw)))
            {
                errors.Add(new ModelError(name, $"The value '{raw}' is invalid."));
            }
        }

        foreach (var property in ListMembers(parameter.Underlying))
        {
            CheckList(http, parameter, property, errors);
        }
    }

    /// <summary>
    /// A form model with none of its fields set.
    /// </summary>
    public static object EmptyModel(Type model)
    {
        // A positional record has no parameterless constructor.
        var parameters = model.GetConstructors()
            .Select(constructor => constructor.GetParameters())
            .MinBy(parameters => parameters.Length) ?? [];

        return Activator.CreateInstance(model, [.. parameters.Select(parameter =>
            parameter.HasDefaultValue ? DefaultOf(parameter)
            : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType)
            : null)])!;
    }

    /// <summary>
    /// The parameter's default value. Reflection gives a nullable enumeration's as its underlying number.
    /// </summary>
    private static object? DefaultOf(ParameterInfo parameter) =>
        parameter.DefaultValue is { } value && Nullable.GetUnderlyingType(parameter.ParameterType) is { IsEnum: true } enumeration
            ? Enum.ToObject(enumeration, value)
            : parameter.DefaultValue;

    /// <summary>
    /// Sets a form model's members from the fields their <c>[FromForm(Name = …)]</c> names, which the framework
    /// ignores.
    /// </summary>
    public static void FillFromForm(HttpContext http, RequestParameter parameter, object model)
    {
        if (!parameter.Info.IsDefined(typeof(FromFormAttribute), inherit: true)
            || !http.Request.HasFormContentType)
        {
            return;
        }

        foreach (var property in SimpleMembers(model.GetType()))
        {
            var values = http.Request.Form[ModelValidation.BoundName(property)];

            if (values.Count == 0)
            {
                continue;
            }

            // MVC binds the first value sent, and a blank one as null.
            if (values[0] is not { } raw || string.IsNullOrWhiteSpace(raw))
            {
                if (!property.PropertyType.IsValueType || Nullable.GetUnderlyingType(property.PropertyType) is not null)
                {
                    property.SetValue(model, null);
                }

                continue;
            }

            var target = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

            if (RequestParameters.Converts(target, raw)
                && Convert(target, raw) is var converted
                && !RequestParameters.IsUndefinedEnum(converted))
            {
                property.SetValue(model, converted);
            }
        }

        foreach (var property in ListMembers(model.GetType()))
        {
            FillList(http, property, model);
        }
    }

    public static string Required(string name) => $"The {name} field is required.";

    public static IResult Errors(int status, IReadOnlyList<Error> errors) =>
        new ErrorResult(status, new ErrorResponse { Errors = errors });

    /// <summary>
    /// A simple value's raw text, and whether it came from the query.
    /// </summary>
    internal static (IReadOnlyList<string?> Values, bool FromQuery) Read(HttpContext http, RequestParameter parameter)
    {
        switch (parameter.Place)
        {
            // MVC splits a header at commas for an array, and joins every one sent for a single value.
            case ValuePlace.Header:
                if (parameter.Info.ParameterType.IsArray)
                {
                    return (http.Request.Headers.GetCommaSeparatedValues(parameter.ModelName), false);
                }

                var header = http.Request.Headers[parameter.ModelName];
                if (header.Count == 0)
                {
                    return ([], false);
                }

                return ([header.ToString()], false);

            case ValuePlace.Query:
                return ([.. http.Request.Query[parameter.ModelName]], true);

            default:
                if (http.Request.RouteValues.TryGetValue(parameter.ModelName, out var routed))
                {
                    return ([routed?.ToString()], false);
                }

                return parameter.Place == ValuePlace.Route
                    ? ([], false)
                    : ([.. http.Request.Query[parameter.ModelName]], true);
        }
    }

    /// <summary>
    /// Runs the parameter's validation attributes against a simple value, recording its source if one fails.
    /// </summary>
    private static void Validate(
        HttpContext http,
        RequestParameter parameter,
        object? value,
        List<ModelError> errors,
        Dictionary<string, ErrorSource> sources,
        ErrorSource source)
    {
        var errorsBefore = errors.Count;

        ModelValidation.ValidateParameter(parameter, value, parameter.ModelName, http.RequestServices, errors);

        if (errors.Count > errorsBefore)
        {
            sources[parameter.ModelName] = source;
        }
    }

    /// <summary>
    /// Adds a failure for each value of an array or list member that does not convert. MVC's messages for these do not name the
    /// member.
    /// </summary>
    private static void CheckList(HttpContext http, RequestParameter parameter, PropertyInfo property, List<ModelError> errors)
    {
        var name = ModelValidation.BoundName(property);
        var declared = ListElement(property.PropertyType)!;
        var element = Nullable.GetUnderlyingType(declared) ?? declared;

        foreach (var value in Sent(http, parameter, property, name))
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (declared.IsValueType && element == declared)
                {
                    errors.Add(new ModelError(name, $"The value '{value}' is invalid."));
                }
            }
            else if (!RequestParameters.Converts(element, value))
            {
                errors.Add(new ModelError(name, $"The value '{value}' is not valid."));
            }
            else if (RequestParameters.IsUndefinedEnum(Convert(element, value)))
            {
                errors.Add(new ModelError(name, $"The value '{value}' is invalid."));
            }
        }
    }

    /// <summary>
    /// Sets an array or list member of a form model from the values sent for it, without those <see cref="CheckList"/>
    /// refuses.
    /// </summary>
    private static void FillList(HttpContext http, PropertyInfo property, object model)
    {
        var values = http.Request.Form[ModelValidation.BoundName(property)];

        if (values.Count == 0)
        {
            return;
        }

        var declared = ListElement(property.PropertyType)!;
        var element = Nullable.GetUnderlyingType(declared) ?? declared;
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(declared))!;

        foreach (var raw in values)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                // MVC binds a blank value as null.
                if (!declared.IsValueType || element != declared)
                {
                    list.Add(null);
                }
            }
            else if (RequestParameters.Converts(element, raw)
                && Convert(element, raw) is var converted
                && !RequestParameters.IsUndefinedEnum(converted))
            {
                list.Add(converted);
            }
        }

        if (!property.PropertyType.IsArray)
        {
            property.SetValue(model, list);
            return;
        }

        var array = Array.CreateInstance(declared, list.Count);
        list.CopyTo(array, 0);
        property.SetValue(model, array);
    }

    /// <summary>
    /// The values sent for a member of a form or query model.
    /// </summary>
    private static IReadOnlyList<string?> Sent(HttpContext http, RequestParameter parameter, PropertyInfo property, string name)
    {
        if (parameter.Info.IsDefined(typeof(FromFormAttribute), inherit: true))
        {
            return http.Request.HasFormContentType ? http.Request.Form[name] : StringValues.Empty;
        }

        if (http.Request.RouteValues.TryGetValue(name, out var routed))
        {
            return [routed?.ToString()];
        }

        if (!ModelValidation.AttributesOf(property).OfType<IFromHeaderMetadata>().Any())
        {
            return http.Request.Query[name];
        }

        return property.PropertyType.IsArray
            ? http.Request.Headers.GetCommaSeparatedValues(name)
            : http.Request.Headers[name];
    }

    /// <summary>
    /// Converts a value that is not blank by its type's converter, in the invariant culture.
    /// </summary>
    private static object? Convert(Type type, string value) =>
        type == typeof(string)
            ? value
            : TypeDescriptor.GetConverter(type).ConvertFromString(null, CultureInfo.InvariantCulture, value);

    /// <summary>
    /// The members of a model that a request may set from a single value.
    /// </summary>
    private static IEnumerable<PropertyInfo> SimpleMembers(Type model) =>
        SettableMembers(model).Where(property => RequestParameters.IsSimple(property.PropertyType));

    /// <summary>
    /// The members of a model that a request may set from several values.
    /// </summary>
    private static IEnumerable<PropertyInfo> ListMembers(Type model) =>
        SettableMembers(model).Where(property =>
            ListElement(property.PropertyType) is { } element && RequestParameters.IsSimple(element));

    /// <summary>
    /// The element type of an array, a list or an interface a list implements, or null for any other type.
    /// </summary>
    private static Type? ListElement(Type type)
    {
        if (type.IsArray)
        {
            return type.GetElementType();
        }

        return type.IsGenericType
            && type.GetGenericArguments() is [var element]
            && type.IsAssignableFrom(typeof(List<>).MakeGenericType(element))
                ? element
                : null;
    }

    private static IEnumerable<PropertyInfo> SettableMembers(Type model) =>
        model.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is { IsPublic: true });

    /// <summary>
    /// The standard error document, written with the application's JSON options.
    /// </summary>
    private sealed class ErrorResult(int status, ErrorResponse response) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = status;

            return httpContext.Response.WriteAsJsonAsync(response, httpContext.RequestServices
                .GetRequiredService<IOptions<JsonOptions>>()
                .Value.SerializerOptions);
        }
    }
}
