using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Http;

namespace Bitwarden.Server.Sdk.Http;

/// <summary>
/// Puts a guarded client's <see cref="SsrfProtectionHandler"/> below every handler the client adds, and turns its
/// primary handler's automatic redirects, cookies and certificate downloads off, after every other configuration of the
/// client has run.
/// </summary>
/// <remarks>
/// <para>
/// A configuration action reaches only the primary handler set when it runs, so one a client names after
/// <see cref="Microsoft.Extensions.DependencyInjection.HttpClientBuilderSsrfExtensions.AddSsrfProtection(Microsoft.Extensions.DependencyInjection.IHttpClientBuilder, bool)"/>
/// would keep its own settings. A filter wraps all of them.
/// </para>
/// <para>
/// The guard goes last among the additional handlers, so the client's own handlers (one attaching a credential, for
/// one) run once for each request the caller sends, above the guard, and never for a redirect the guard follows. Only
/// a handler a filter registered before this one adds afterwards, such as the factory's logging handler, sits below it.
/// </para>
/// <para>
/// The primary handler must be a <see cref="SocketsHttpHandler"/>, whose automatic redirects, cookies and certificate
/// downloads are turned off: cookies would be kept by the address the guard sends each request to, which many hosts
/// can share, and the runtime downloads a certificate outside the guard. Any other
/// handler, a <see cref="DelegatingHandler"/> wrapping one among them, fails the client's creation: it would see every
/// redirect hop. So does a chain policy with <see cref="X509ChainTrustMode.CustomRootTrust"/>, as
/// <c>InternalTls.ChainPolicy</c> sets: a client is guarded or calls the deployment's own services, never both.
/// </para>
/// </remarks>
/// <param name="name">The guarded client's name; null when every client is guarded.</param>
/// <param name="applies">Whether the guard applies, read from the client's services.</param>
internal sealed class SsrfPrimaryHandlerFilter(string? name, Func<IServiceProvider, bool> applies) : IHttpMessageHandlerBuilderFilter
{
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
    {
        next(builder);

        if (name is not null && builder.Name != name)
        {
            return;
        }

        if (!applies(builder.Services))
        {
            return;
        }

        // A client whose handlers were cleared afterwards (a test answering in process, for one) has no guard to set
        // up, and is left as it is.
        if (builder.AdditionalHandlers.OfType<SsrfProtectionHandler>().FirstOrDefault() is not { } guard)
        {
            return;
        }

        builder.AdditionalHandlers.Remove(guard);
        builder.AdditionalHandlers.Add(guard);

        // A primary handler that hands requests on (a wrapper) would sit below the guard and see every redirect hop.
        if (builder.PrimaryHandler is not SocketsHttpHandler sender)
        {
            throw new InvalidOperationException(
                $"SSRF protection on the '{builder.Name}' client needs a SocketsHttpHandler as its primary handler, and found {builder.PrimaryHandler.GetType().Name}. Configure a SocketsHttpHandler with the same settings instead, and add any other handler with AddHttpMessageHandler.");
        }

        // A client that trusts only its own roots calls the deployment's own services, where the guard would refuse
        // it; a guarded client that trusted them would let a stolen internal authority's key impersonate any host.
        if (sender.SslOptions.CertificateChainPolicy is { TrustMode: X509ChainTrustMode.CustomRootTrust })
        {
            throw new InvalidOperationException(
                $"SSRF protection on the '{builder.Name}' client can't use a chain policy that trusts its own roots (CustomRootTrust). Guard a client that calls addresses outside Bitwarden, and give InternalTls.ChainPolicy only to a separate client that calls your own services.");
        }

        sender.AllowAutoRedirect = false;
        sender.UseCookies = false;

        // A server's certificate can name an address to download its issuer from, and the runtime fetches it with its
        // own client, which the guard never sees. A policy set here replaces the handler's revocation setting, so that
        // setting is carried over.
        sender.SslOptions.CertificateChainPolicy ??= new X509ChainPolicy
        {
            RevocationMode = sender.SslOptions.CertificateRevocationCheckMode,
        };
        sender.SslOptions.CertificateChainPolicy.DisableCertificateDownloads = true;
        guard.Sender = sender;
    };
}
