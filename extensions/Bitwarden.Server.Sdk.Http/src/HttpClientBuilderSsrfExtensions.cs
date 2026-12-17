using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Extension methods for registering SSRF protection on named HTTP clients.
/// </summary>
/// <remarks>
/// A service sends a request whose destination someone outside Bitwarden chose (an organization's identity provider,
/// a webhook) through this guard.
/// </remarks>
public static class HttpClientBuilderSsrfExtensions
{
    /// <summary>
    /// Guards an HTTP client against SSRF: each request, and each redirect hop the guard follows, is refused when its
    /// host resolves to an internal address or doesn't resolve, and is sent to the address that was checked.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The client's primary handler must be a <see cref="SocketsHttpHandler"/> (the default); creating the client fails
    /// otherwise, and when its chain policy trusts only its own roots, as
    /// <see cref="Bitwarden.Server.Sdk.Http.InternalTls.ChainPolicy"/>'s does. Its automatic redirects, cookies and certificate downloads are turned off, and a synchronous
    /// <see cref="HttpClient.Send(HttpRequestMessage)"/> is refused. The guard runs below every other handler the client
    /// adds, so those run once for each request the caller sends and never for a redirect the guard follows.
    /// </para>
    /// <para>
    /// A client guarded more than once, by <see cref="HttpClientFactoryServiceCollectionExtensions.ConfigureHttpClientDefaults"/>
    /// and by its own registration for one, gets one guard, from the registration that applies first, with that
    /// registration's <paramref name="followRedirects"/>. Every client's defaults apply before its own registrations.
    /// </para>
    /// </remarks>
    /// <param name="builder">The <see cref="IHttpClientBuilder"/> to configure.</param>
    /// <param name="followRedirects">
    /// When <c>true</c> (default), the handler follows HTTP redirects and validates each hop against
    /// SSRF rules. When <c>false</c>, the handler validates the initial request only and returns
    /// redirect responses as-is to the caller. Use <c>false</c> for clients that implement their
    /// own redirect-following logic.
    /// </param>
    /// <returns>The <see cref="IHttpClientBuilder"/> so that additional calls can be chained.</returns>
    public static IHttpClientBuilder AddSsrfProtection(this IHttpClientBuilder builder, bool followRedirects = true) =>
        builder.AddSsrfProtection(_ => true, followRedirects);

    /// <summary>
    /// <see cref="AddSsrfProtection(IHttpClientBuilder, bool)"/> in Bitwarden's cloud only: a self-hosted install's
    /// client is left as it was, following redirects itself.
    /// </summary>
    /// <remarks>
    /// Suits a client such as an OpenID Connect back-channel: a self-hosted install's identity provider often runs on
    /// the same private network, and the guard has no allowlist.
    /// Read from <see cref="IBitwardenEnvironment.SelfHosted"/> when the client's handlers are built, and registers
    /// <see cref="IBitwardenEnvironment"/> when nothing has.
    /// </remarks>
    /// <param name="builder">The <see cref="IHttpClientBuilder"/> to configure.</param>
    /// <param name="followRedirects">As <see cref="AddSsrfProtection(IHttpClientBuilder, bool)"/>.</param>
    /// <returns>The <see cref="IHttpClientBuilder"/> so that additional calls can be chained.</returns>
    public static IHttpClientBuilder AddCloudSsrfProtection(this IHttpClientBuilder builder, bool followRedirects = true)
    {
        builder.Services.AddBitwardenEnvironment();
        return builder.AddSsrfProtection(
            services => !services.GetRequiredService<IBitwardenEnvironment>().SelfHosted, followRedirects);
    }

    private static IHttpClientBuilder AddSsrfProtection(
        this IHttpClientBuilder builder, Func<IServiceProvider, bool> applies, bool followRedirects)
    {
        builder.ConfigureAdditionalHttpMessageHandlers((handlers, services) =>
        {
            // A client guarded twice (by every client's defaults and by its own registration, say) keeps one guard: a
            // second, below the first, would follow a redirect itself, and the first would refuse its answer.
            if (applies(services) && !handlers.OfType<SsrfProtectionHandler>().Any())
            {
                var logger = services.GetRequiredService<ILogger<SsrfProtectionHandler>>();
                handlers.Add(new SsrfProtectionHandler(logger, services.GetRequiredService<SsrfResolver>())
                {
                    FollowRedirects = followRedirects,
                });
            }
        });

        // A filter runs after every configuration action, so it sets up the primary handler the client ends up with,
        // even one the client names after this call.
        builder.Services.TryAddSingleton<SsrfResolver>();
        builder.Services.AddSingleton<IHttpMessageHandlerBuilderFilter>(
            new SsrfPrimaryHandlerFilter(builder.Name, applies));

        return builder;
    }
}
