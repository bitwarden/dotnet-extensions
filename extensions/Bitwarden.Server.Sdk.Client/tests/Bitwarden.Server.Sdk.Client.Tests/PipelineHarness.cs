using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Idempotency;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bitwarden.Server.Sdk.Client.Tests;

internal static class PipelineHarness
{
    internal const string Callee = "callee-service";

    internal static ServiceProvider Services(
        Scripted callee,
        TimeProvider? clock = null,
        Action<BitwardenClientOptions>? configure = null,
        HttpMessageHandler? identity = null,
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IServiceCollection>? register = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"Services:{Callee}:BaseAddress"] = "http://callee.invalid",
                [$"Services:{Callee}:IdentityUri"] = "http://identity.invalid",
                [$"Services:{Callee}:CallerName"] = "caller",
                [$"Services:{Callee}:CallerSecret"] = "made-up-for-tests",
            })
            .AddInMemoryCollection(settings ?? new Dictionary<string, string?>())
            .Build());
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        if (clock is not null)
        {
            services.AddSingleton(clock);
        }

        register?.Invoke(services);

        services.AddBitwardenClient<Probe, Probe>(Callee, ["callee.read"], options =>
            {
                options.RetryDelay = TimeSpan.Zero;
                configure?.Invoke(options);
            })
            .ConfigurePrimaryHttpMessageHandler(() => callee);
        services.AddHttpClient(ServiceTokenProvider.TokenClientName)
            .ConfigurePrimaryHttpMessageHandler(() => identity ?? new SwitchableIdentity());

        return services.BuildServiceProvider();
    }

    internal static HttpResponseMessage Ok(HttpRequestMessage request) => new(HttpStatusCode.OK);

    internal static HttpResponseMessage Refused(HttpRequestMessage request) =>
        throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused (callee.invalid:80)");

    internal static HttpResponseMessage NeverOpened(HttpRequestMessage request) =>
        throw new HttpRequestException(
            HttpRequestError.ConnectionError,
            "Connection refused (callee.invalid:80)",
            new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused));

    internal static HttpResponseMessage Hang(HttpRequestMessage request) => throw new UnreachableException();

    internal static HttpResponseMessage StillRunning(HttpRequestMessage request)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"errors":[{"status":"409","code":"conflict","title":"t","detail":"still running"}]}""",
                Encoding.UTF8,
                "application/json"),
        };
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
        return response;
    }

    internal static HttpResponseMessage Conflict(HttpRequestMessage request) =>
        new(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"errors":[{"status":"409","code":"conflict","title":"t","detail":"stale version"}]}""",
                Encoding.UTF8,
                "application/json"),
        };

    internal static Func<HttpRequestMessage, HttpResponseMessage> ProxyErrorPage(HttpStatusCode status) => _ =>
        new HttpResponseMessage(status) { Content = new StringContent("<html>bad gateway</html>", Encoding.UTF8, "text/html") };

    internal static Func<HttpRequestMessage, HttpResponseMessage> ErrorDocument(HttpStatusCode status) => _ =>
        new HttpResponseMessage(status)
        {
            Content = new StringContent(
                """{"errors":[{"status":"500","code":"internal-error","title":"t","detail":"d"}]}""",
                Encoding.UTF8,
                "application/json"),
        };

    public sealed class Probe(HttpClient http)
    {
        public async Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            CancellationToken cancellationToken,
            object? body = null,
            string? key = null,
            string address = "things")
        {
            using var request = new HttpRequestMessage(method, address);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            if (key is not null)
            {
                request.Headers.Add(IdempotencyKeys.Header, key);
            }

            return await http.SendAsync(request, cancellationToken);
        }
    }

    public sealed record Attempt(string? Key, string? Body, string? Organization, string? User = null, string? Provider = null);

    internal sealed class Scripted(params Func<HttpRequestMessage, HttpResponseMessage>[] script) : HttpMessageHandler
    {
        public ConcurrentQueue<Attempt> Attempts { get; } = new();

        // Runs before the attempt's step, so a test can act while an attempt is in flight without racing a timer.
        public Action? Arrived { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Attempts.Enqueue(new Attempt(
                request.Headers.TryGetValues(IdempotencyKeys.Header, out var keys) ? keys.Single() : null,
                body,
                request.Headers.TryGetValues(BitwardenHeaders.Organization, out var organizations) ? organizations.Single() : null,
                request.Headers.TryGetValues(BitwardenHeaders.User, out var users) ? users.Single() : null,
                request.Headers.TryGetValues(BitwardenHeaders.Provider, out var providers) ? providers.Single() : null));
            Arrived?.Invoke();

            var step = script[Math.Min(Attempts.Count - 1, script.Length - 1)];
            if (step == Hang)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return step(request);
        }
    }

    internal sealed class SwitchableIdentity : HttpMessageHandler
    {
        public bool Down { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Down
                ? throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused (identity.invalid:80)")
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"access_token":"token-1","expires_in":3600,"token_type":"Bearer"}""",
                        Encoding.UTF8,
                        "application/json"),
                });
    }
}
