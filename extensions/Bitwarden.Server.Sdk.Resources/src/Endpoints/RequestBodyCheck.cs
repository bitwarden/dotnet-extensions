using System.Net.Mime;
using System.Reflection;
using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Reads a handler's plain JSON body before the framework does, and refuses one that cannot be read.
/// </summary>
/// <remarks>
/// Must answer as an ASP.NET Core MVC controller does, with the same statuses and messages in the same order. The
/// framework's own refusal is an empty <c>400</c>.
/// </remarks>
internal static class RequestBodyCheck
{
    /// <summary>
    /// The message refusing an empty body where one is required.
    /// </summary>
    internal const string EmptyBody = "A non-empty request body is required.";

    /// <summary>
    /// The message refusing a JSON body in a charset other than UTF-8.
    /// </summary>
    internal const string UnsupportedCharset = "The request body must be encoded as UTF-8.";

    /// <summary>
    /// The media types a JSON body may be sent as, in the order the API's document lists them.
    /// </summary>
    internal static readonly string[] JsonMediaTypes = ["application/json", "text/json", "application/*+json"];

    /// <summary>
    /// The methods whose endpoints the framework never infers a body for.
    /// </summary>
    private static readonly HashSet<string> BodilessMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        HttpMethods.Connect, HttpMethods.Delete, HttpMethods.Get, HttpMethods.Head, HttpMethods.Options, HttpMethods.Trace,
    };

    /// <summary>
    /// Wraps the endpoint's request delegate to run the operation's <see cref="IAuthorizesOperation"/> attributes and
    /// then read its plain body.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The framework would read a list of simple values from the body, and the handler does not say to.
    /// </exception>
    public static void Apply(EndpointBuilder endpoint, MethodInfo method, IServiceProvider services)
    {
        if (endpoint.RequestDelegate is not { } inner)
        {
            return;
        }

        var authorizations = (method.DeclaringType?.GetCustomAttributes(inherit: true) ?? [])
            .Concat(method.GetCustomAttributes(inherit: true))
            .OfType<IAuthorizesOperation>()
            .ToArray();
        var parameters = RequestParameters.For(method, services, new List<string>());

        if (InfersBody(endpoint) && parameters.FirstOrDefault(IsUnplacedList) is { } list)
        {
            throw new InvalidOperationException(
                $"'{StandardEndpointConvention.NameOf(method)}' takes the list '{list.ModelName}' without saying where it is "
                + "sent: declare [FromQuery] or [FromBody] on it.");
        }

        var body = parameters.FirstOrDefault(parameter => parameter.Kind == ParameterKind.Body);
        var acceptsInvalid = AcceptsInvalid(method);

        if (body is not null && !endpoint.Metadata.OfType<IAcceptsMetadata>().Any(metadata => metadata is Attribute))
        {
            // Routing would refuse a media type before the operation's authorization, giving an anonymous caller a 401.
            foreach (var inferred in endpoint.Metadata.OfType<IAcceptsMetadata>().ToList())
            {
                endpoint.Metadata.Remove(inferred);
            }
        }

        if (authorizations.Length == 0 && body is null)
        {
            return;
        }

        var options = services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;

        endpoint.RequestDelegate = async http =>
        {
            foreach (var authorization in authorizations)
            {
                await authorization.AuthorizeAsync(http);
            }

            if (body is not null)
            {
                if (await Check(http, body, options, acceptsInvalid) is { } failure)
                {
                    // MVC refuses an unsupported media type even without [ApiController].
                    if (!acceptsInvalid || failure.StatusCode == StatusCodes.Status415UnsupportedMediaType)
                    {
                        await Refuse(http, parameters, failure).ExecuteAsync(http);
                        return;
                    }

                    Keep(http);
                    Neutralize(http.Request);
                }
                else if (!http.Request.HasJsonContentType() || HasQuotedCharset(http.Request.ContentType))
                {
                    // The framework refuses text/json, and throws on a charset in quotes.
                    http.Request.ContentType = MediaTypeNames.Application.Json;
                }
            }

            await inner(http);
        };
    }

    /// <summary>
    /// Whether the handler, or its class, lets an invalid request through.
    /// </summary>
    internal static bool AcceptsInvalid(MethodInfo method) =>
        method.IsDefined(typeof(AcceptsInvalidRequestsAttribute), inherit: true)
        || method.DeclaringType?.IsDefined(typeof(AcceptsInvalidRequestsAttribute), inherit: true) == true;

    /// <summary>
    /// Whether the framework reads a parameter it cannot place from the endpoint's body.
    /// </summary>
    private static bool InfersBody(EndpointBuilder endpoint) =>
        !(endpoint.Metadata.OfType<IHttpMethodMetadata>().LastOrDefault()?.HttpMethods ?? []).Any(BodilessMethods.Contains);

    private static bool IsUnplacedList(RequestParameter parameter) =>
        parameter is { Kind: ParameterKind.Simple, Place: ValuePlace.RouteOrQuery, Info.ParameterType.IsArray: true };

    /// <summary>
    /// Keeps the body as sent, for the handler to read as an <see cref="UnreadableRequestBody"/>.
    /// </summary>
    private static void Keep(HttpContext http)
    {
        if (http.Request.Body is MemoryStream buffer && buffer.Length > 0)
        {
            http.Features.Set(new UnreadableRequestBody(buffer.ToArray()));
        }
    }

    /// <summary>
    /// Replaces the body with a JSON <c>null</c>.
    /// </summary>
    private static void Neutralize(HttpRequest request)
    {
        request.Body = new MemoryStream("null"u8.ToArray());
        request.ContentType = MediaTypeNames.Application.Json;
        request.ContentLength = 4;
    }

    private static async Task<BodyFailure?> Check(HttpContext http, RequestParameter body, JsonSerializerOptions options, bool acceptsInvalid)
    {
        var request = http.Request;

        var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, http.RequestAborted);
        buffer.Position = 0;
        request.Body = buffer;

        try
        {
            // With [ApiController], MVC refuses a required body that has no media type with a 415, even an empty one.
            if ((acceptsInvalid || !body.Required)
                && buffer.Length == 0
                && string.IsNullOrEmpty(request.ContentType))
            {
                return NoBody(body);
            }

            if (!IsJson(request.ContentType))
            {
                return new BodyFailure(StatusCodes.Status415UnsupportedMediaType, string.Empty, string.Empty);
            }

            // The body is read as UTF-8 here, and the framework would read it in the charset declared.
            if (!IsUtf8(request.ContentType))
            {
                return new BodyFailure(StatusCodes.Status415UnsupportedMediaType, string.Empty, UnsupportedCharset);
            }

            if (buffer.Length == 0)
            {
                return NoBody(body);
            }

            // MVC reads a JSON null as no body.
            return await JsonSerializer.DeserializeAsync(buffer, body.Info.ParameterType, options, http.RequestAborted) is null
                ? NoBody(body)
                : null;
        }
        catch (JsonException unreadable)
        {
            return new BodyFailure(StatusCodes.Status422UnprocessableEntity, unreadable.Path ?? string.Empty, unreadable.Message);
        }
        finally
        {
            buffer.Position = 0;
        }
    }

    /// <summary>
    /// The failure for a request that sent no body, or null where the body is optional.
    /// </summary>
    private static BodyFailure? NoBody(RequestParameter body) =>
        body.Required ? new BodyFailure(StatusCodes.Status422UnprocessableEntity, string.Empty, EmptyBody) : null;

    /// <summary>
    /// The refusal of an unreadable body, with every other value of the request that cannot be read.
    /// </summary>
    private static IResult Refuse(HttpContext http, IReadOnlyList<RequestParameter> parameters, BodyFailure failure)
    {
        var errors = new List<ModelError>();
        var sources = new Dictionary<string, ErrorSource>(StringComparer.OrdinalIgnoreCase);

        foreach (var parameter in parameters)
        {
            switch (parameter.Kind)
            {
                case ParameterKind.Simple:
                    RequestRefusal.CheckSimple(http, parameter, errors, sources);
                    break;

                // An unreadable query value throws here, and its refusal replaces the body's.
                case ParameterKind.Bound when RequestParameters.IsQueryType(parameter.Info.ParameterType):
                    if (RequestParameters.BindQueryType(parameter.Info, http.Request) is null && parameter.Required)
                    {
                        errors.Add(new ModelError(string.Empty, RequestRefusal.Required(parameter.DisplayName)));
                    }

                    break;

                case ParameterKind.Model:
                    RequestRefusal.CheckMembers(http, parameter, errors);
                    break;

                case ParameterKind.Body when failure.StatusCode == StatusCodes.Status422UnprocessableEntity:
                    errors.Add(new ModelError(failure.Key, failure.Message));
                    break;
            }
        }

        if (failure.StatusCode != StatusCodes.Status415UnsupportedMediaType)
        {
            return RequestRefusal.Unprocessable(errors, sources, parameters);
        }

        // A result without a body gets the standard error document from the status-code writer, which asks for JSON.
        return failure.Message.Length == 0
            ? Results.StatusCode(StatusCodes.Status415UnsupportedMediaType)
            : RequestRefusal.Errors(StatusCodes.Status415UnsupportedMediaType,
            [
                new Error
                {
                    Status = StatusCodes.Status415UnsupportedMediaType.ToString(),
                    Code = ErrorCodes.UnsupportedMediaType,
                    Title = ErrorTitles.UnsupportedMediaType,
                    Detail = failure.Message,
                },
            ]);
    }

    private static bool HasQuotedCharset(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed) && parsed.Charset.StartsWith("\"", StringComparison.Ordinal);

    private static bool IsUtf8(string? contentType) =>
        !MediaTypeHeaderValue.TryParse(contentType, out var parsed)
        || !parsed.Charset.HasValue
        || HeaderUtilities.RemoveQuotes(parsed.Charset).Equals("utf-8", StringComparison.OrdinalIgnoreCase);

    private static bool IsJson(string? contentType)
    {
        if (!MediaTypeHeaderValue.TryParse(contentType, out var parsed))
        {
            return false;
        }

        var type = parsed.MediaType.Value ?? string.Empty;

        return type.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || type.Equals("text/json", StringComparison.OrdinalIgnoreCase)
            || (type.StartsWith("application/", StringComparison.OrdinalIgnoreCase)
                && type.EndsWith("+json", StringComparison.OrdinalIgnoreCase));
    }
}
