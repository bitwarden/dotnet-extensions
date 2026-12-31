using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// What proves whom the request being handled is for (<see cref="ICallerProof"/>), for this service's
/// own calls to exchange their context token from.
/// </summary>
/// <remarks>
/// <para>
/// At a product service, the bearer token in the request's <c>Authorization</c> header, when the validated token names
/// a party (<see cref="TokenClients.KindOf"/>: a person, an organization, a machine account or an access connector;
/// never a Send's); at a domain service, the context token another service's call carried, once verified. Holds nothing: it reads
/// the request, as <see cref="IContext"/> does.
/// </para>
/// <para>
/// The header's token is the one the scheme validated unless the service's <c>OnMessageReceived</c> takes a token
/// from somewhere else. Such a service registers its own <see cref="ICallerProof"/>.
/// </para>
/// </remarks>
/// <param name="accessor">Supplies the request being handled.</param>
/// <param name="isProductService">Whether the proof is the session rather than a context token.</param>
internal sealed class CallerProof(IHttpContextAccessor accessor, bool isProductService) : ICallerProof
{
    private const string Bearer = "Bearer ";

    /// <inheritdoc />
    public string? SubjectToken => accessor.HttpContext is not { } http
        ? null
        : isProductService
            ? CallerSession.Of(http) is { } session
              && TokenClients.KindOf(session) is not (TokenClientKind.None or TokenClientKind.Send)
              && http.Request.Headers.Authorization.FirstOrDefault() is { } authorization
              && authorization.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase)
                ? authorization[Bearer.Length..].Trim()
                : null
            : InternalCaller.Is(CallerSession.Of(http))
                ? ContextHeaders.Verified(http)?.Token
                : null;
}
