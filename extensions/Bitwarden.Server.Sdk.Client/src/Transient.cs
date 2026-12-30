using System.Net;
using System.Net.Sockets;
using Bitwarden.Server.Sdk.Idempotency;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// What counts as a service not being there, rather than the service answering.
/// </summary>
internal static class Transient
{
    /// <summary>
    /// A connection that failed before any answer: refused, reset, a name that didn't resolve, or a response cut off.
    /// Never a TLS failure, which is configuration and fails the same way every time.
    /// </summary>
    public static bool Is(HttpRequestException exception) =>
        exception.HttpRequestError is HttpRequestError.ConnectionError
            or HttpRequestError.NameResolutionError
            or HttpRequestError.ResponseEnded
            or HttpRequestError.HttpProtocolError
            or HttpRequestError.ProxyTunnelError
        // .NET gives a reset of an open connection no error of its own.
        || exception is { HttpRequestError: HttpRequestError.Unknown, InnerException: IOException { InnerException: SocketException } };

    /// <summary>
    /// A connection that never opened: refused, a name that didn't resolve, or a proxy that wouldn't tunnel. Nothing of
    /// the request reached the callee.
    /// </summary>
    public static bool NeverSent(HttpRequestException exception) =>
        exception.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ProxyTunnelError
        || (exception.HttpRequestError is HttpRequestError.ConnectionError
            && exception.InnerException is SocketException
            {
                SocketErrorCode: SocketError.ConnectionRefused
                    or SocketError.HostUnreachable
                    or SocketError.NetworkUnreachable
                    or SocketError.HostNotFound
            });

    /// <summary>
    /// A <c>502</c>, <c>503</c> or <c>504</c> from something in front of the service (a proxy, a load balancer), not an
    /// answer of the service's own, which carries a JSON error document.
    /// </summary>
    public static bool Is(HttpResponseMessage response)
    {
        var unavailable = response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
        var servicesOwnAnswer = response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.OrdinalIgnoreCase) ?? false;

        return unavailable && !servicesOwnAnswer;
    }

    /// <summary>
    /// The callee still running an earlier attempt of this keyed write: a <c>409</c> with <c>Retry-After</c>.
    /// </summary>
    public static bool StillRunning(HttpRequestMessage request, HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Conflict
        && response.Headers.RetryAfter is not null
        && request.Headers.Contains(IdempotencyKeys.Header);

    /// <summary>
    /// How long a <c>Retry-After</c> asks to wait, at most <paramref name="limit"/>.
    /// </summary>
    /// <param name="response">The answer that asks.</param>
    /// <param name="limit">The longest wait to give.</param>
    /// <param name="now">The time a <c>Retry-After</c> that is a date is measured from.</param>
    public static TimeSpan RetryAfter(HttpResponseMessage response, TimeSpan limit, DateTimeOffset now)
    {
        var after = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - now,
            _ => TimeSpan.Zero,
        };

        return after < TimeSpan.Zero ? TimeSpan.Zero : after > limit ? limit : after;
    }
}
