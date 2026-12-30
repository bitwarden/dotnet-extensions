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
            or HttpRequestError.ProxyTunnelError;
}
