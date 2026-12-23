using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.RegularExpressions;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Completes the API explorer's description of each standard endpoint, which the OpenAPI document is generated from.
/// </summary>
/// <remarks>
/// Must describe an endpoint as an ASP.NET Core MVC controller action is described. The framework's description
/// leaves out the platform's query types and names a resource document for its type.
/// </remarks>
/// <param name="services">The application's services.</param>
internal sealed class StandardEndpointApiDescriptionProvider(IServiceProvider services) : IApiDescriptionProvider
{
    private const string EndpointsSuffix = "Endpoints";

    private static readonly Regex RouteConstraint = new(@"\{(?<name>[^{}:]+):[^{}]*\}", RegexOptions.Compiled);

    // MVC's own metadata provider is not registered in a service without controllers.
    private static readonly ModelMetadataProvider Metadata = new DefaultModelMetadataProvider(new DeclaredValidation());

    public int Order => 0;

    public void OnProvidersExecuting(ApiDescriptionProviderContext context)
    {
    }

    public void OnProvidersExecuted(ApiDescriptionProviderContext context)
    {
        foreach (var description in context.Results)
        {
            var endpoint = description.ActionDescriptor.EndpointMetadata;

            if (endpoint is null
                || !endpoint.OfType<StandardEndpointMetadata>().Any()
                || endpoint.OfType<MethodInfo>().LastOrDefault() is not { } method)
            {
                continue;
            }

            Describe(description, method);
        }
    }

    /// <summary>
    /// The name a handler's class is published under: its own, without an <c>Endpoints</c> suffix.
    /// </summary>
    internal static string ControllerName(Type declaring) =>
        declaring.Name.EndsWith(EndpointsSuffix, StringComparison.Ordinal) && declaring.Name.Length > EndpointsSuffix.Length
            ? declaring.Name[..^EndpointsSuffix.Length]
            : declaring.Name;

    private void Describe(ApiDescription description, MethodInfo method)
    {
        // The document transformers find an operation by its path without constraints.
        if (description.RelativePath is { } path && path.Contains(':', StringComparison.Ordinal))
        {
            description.RelativePath = RouteConstraint.Replace(path, "{${name}}");
        }

        // The OpenAPI generator tags an operation with its "controller" route value.
        if (method.DeclaringType is { } declaring)
        {
            description.ActionDescriptor.RouteValues["controller"] = ControllerName(declaring);
            description.ActionDescriptor.RouteValues["action"] = method.Name;
        }

        var parameters = RequestParameters.For(method, services, new List<string>());
        var described = description.ParameterDescriptions.ToList();
        var ordered = new List<ApiParameterDescription>(described.Count);

        description.ActionDescriptor.Parameters = [.. method.GetParameters().Select(parameter => new HandlerParameterDescriptor
        {
            Name = parameter.Name ?? string.Empty,
            ParameterType = parameter.ParameterType,
            ParameterInfo = parameter,
            BindingInfo = BindingInfoFor(parameters.FirstOrDefault(requestParameter => requestParameter.Info == parameter)),
        })];

        foreach (var parameter in parameters)
        {
            var descriptor = description.ActionDescriptor.Parameters[parameter.Index];

            switch (parameter.Kind)
            {
                case ParameterKind.Simple:
                case ParameterKind.Body:
                    if (described.FirstOrDefault(candidate => candidate.ParameterDescriptor?.Name == parameter.Info.Name) is { } existing)
                    {
                        existing.ParameterDescriptor = descriptor;
                        ordered.Add(existing);
                    }

                    if (parameter.Kind == ParameterKind.Body && description.SupportedRequestFormats.Count == 0)
                    {
                        SetRequestFormats(description, RequestBodyCheck.JsonMediaTypes);
                    }

                    break;

                // The framework names it for its type, so it is found by its source.
                case ParameterKind.Document:
                    if (described.FirstOrDefault(candidate => candidate.Source == BindingSource.Body) is { } body)
                    {
                        body.Name = parameter.Info.Name ?? body.Name;
                        body.ParameterDescriptor = descriptor;
                        body.ModelMetadata = Metadata.GetMetadataForParameter(parameter.Info);
                        ordered.Add(body);
                    }

                    break;

                // The framework describes a form model as one body, where MVC describes each field.
                case ParameterKind.Model when parameter.Info.IsDefined(typeof(FromFormAttribute), inherit: true):
                    described.RemoveAll(candidate => candidate.Type == parameter.Info.ParameterType
                        || candidate.ParameterDescriptor?.Name == parameter.Info.Name);
                    ordered.AddRange(FormFields(parameter.Underlying, descriptor));

                    var consumed = description.ActionDescriptor.EndpointMetadata?.OfType<ConsumesAttribute>()
                        .SelectMany(consumes => consumes.ContentTypes)
                        .ToList();
                    SetRequestFormats(description, consumed is { Count: > 0 } ? consumed : ["application/x-www-form-urlencoded"]);

                    break;

                case ParameterKind.Bound when RequestParameters.IsQueryType(parameter.Info.ParameterType):
                    ordered.Add(new ApiParameterDescription
                    {
                        Name = PageParameterName(parameter.Info.ParameterType) ?? parameter.Info.Name ?? string.Empty,
                        Source = BindingSource.Custom,
                        Type = parameter.Info.ParameterType,
                        IsRequired = false,
                        DefaultValue = DefaultOf(parameter.Info),
                        ParameterDescriptor = descriptor,
                        ModelMetadata = Metadata.GetMetadataForParameter(parameter.Info),
                    });
                    break;
            }
        }

        // The framework describes a body of type void for a handler that declares [Consumes] and reads the raw
        // request, which MVC does not describe.
        ordered.AddRange(described.Where(candidate => !ordered.Contains(candidate)
            && !(candidate.Type == typeof(void) && candidate.Source == BindingSource.Body)));

        description.ParameterDescriptions.Clear();
        foreach (var parameterDescription in ordered)
        {
            description.ParameterDescriptions.Add(parameterDescription);
        }

        if (parameters.Any(parameter => parameter.Kind == ParameterKind.Document))
        {
            SetRequestFormats(description, RequestBodyCheck.JsonMediaTypes);
        }
    }

    /// <summary>
    /// Describes each settable property of a form model under the name it is sent as.
    /// </summary>
    private static IEnumerable<ApiParameterDescription> FormFields(Type model, ParameterDescriptor descriptor) =>
        model.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is { IsPublic: true })
            .Select(property => new ApiParameterDescription
            {
                Name = ModelValidation.BoundName(property),
                Source = BindingSource.Form,
                Type = property.PropertyType,
                ParameterDescriptor = descriptor,
                ModelMetadata = Metadata.GetMetadataForProperty(model, property.Name),
            });

    private static void SetRequestFormats(ApiDescription description, IEnumerable<string> mediaTypes)
    {
        description.SupportedRequestFormats.Clear();

        foreach (var mediaType in mediaTypes)
        {
            description.SupportedRequestFormats.Add(new ApiRequestFormat { MediaType = mediaType });
        }
    }

    /// <summary>
    /// The query parameter a page type is read from, or null for any other type.
    /// </summary>
    private static string? PageParameterName(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        return underlying == typeof(PageNumber) ? PageNumber.Parameter
            : underlying == typeof(PageSize) ? PageSize.Parameter
            : underlying == typeof(PageAfter) ? PageAfter.Parameter
            : null;
    }

    /// <summary>
    /// The parameter's default value, or null when it declares none.
    /// </summary>
    private static object? DefaultOf(ParameterInfo parameter)
    {
        if (!parameter.HasDefaultValue)
        {
            return null;
        }

        var value = parameter.DefaultValue;

        // Reflection reads "= default" on a value type as null or DBNull.
        if (value is null or DBNull
            && parameter.ParameterType.IsValueType
            && Nullable.GetUnderlyingType(parameter.ParameterType) is null)
        {
            return Activator.CreateInstance(parameter.ParameterType);
        }

        return value is DBNull ? null : value;
    }

    private static BindingInfo? BindingInfoFor(RequestParameter? parameter) => parameter?.Kind switch
    {
        ParameterKind.Body or ParameterKind.Document => new BindingInfo { BindingSource = BindingSource.Body },
        ParameterKind.Bound => new BindingInfo { BindingSource = BindingSource.Custom },
        ParameterKind.Simple => new BindingInfo
        {
            BindingSource = parameter.Place switch
            {
                ValuePlace.Header => BindingSource.Header,
                ValuePlace.Query => BindingSource.Query,
                ValuePlace.Route => BindingSource.Path,
                _ => null,
            },
            BinderModelName = parameter.ModelName == parameter.Info.Name ? null : parameter.ModelName,
        },
        ParameterKind.Ignored => new BindingInfo { BindingSource = BindingSource.Services },
        _ => null,
    };

    /// <summary>
    /// Copies a member's validation attributes to its metadata, where the OpenAPI generator reads a field's bounds.
    /// </summary>
    private sealed class DeclaredValidation : ICompositeMetadataDetailsProvider
    {
        public void CreateBindingMetadata(BindingMetadataProviderContext context)
        {
        }

        public void CreateDisplayMetadata(DisplayMetadataProviderContext context)
        {
        }

        public void CreateValidationMetadata(ValidationMetadataProviderContext context)
        {
            foreach (var attribute in context.Attributes.OfType<ValidationAttribute>())
            {
                context.ValidationMetadata.ValidatorMetadata.Add(attribute);
            }
        }
    }
}
