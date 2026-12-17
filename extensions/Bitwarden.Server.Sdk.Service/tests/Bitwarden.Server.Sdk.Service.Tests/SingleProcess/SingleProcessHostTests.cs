using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Bitwarden.Server.Sdk.Service.SingleProcess;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Service.Tests.SingleProcess;

/// <summary>
/// Several services in one process, each in its own container, behind one web server that passes each request to the
/// service listening on its port.
/// </summary>
public sealed class SingleProcessHostTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Each service answers on its own port, from its own container: both register the same type, and each resolves its own.
    [Fact]
    public async Task EachService_AnswersOnItsOwnPort_FromItsOwnContainer()
    {
        var (alphaPort, betaPort) = (FreePort(), FreePort());
        await using var host = SingleProcessHost.Build([], [Probe("alpha", alphaPort), Probe("beta", betaPort)]);
        await host.StartAsync(Token);

        try
        {
            Assert.Equal("alpha", await GetAsync(alphaPort, "/whoami"));
            Assert.Equal("beta", await GetAsync(betaPort, "/whoami"));
        }
        finally
        {
            await host.StopAsync(Token);
        }
    }

    // The settings the host gives one service reach no other.
    [Fact]
    public async Task SettingsTheHostGivesAService_NoOtherServiceSees()
    {
        var (alphaPort, betaPort) = (FreePort(), FreePort());
        await using var host = SingleProcessHost.Build([], [
            Probe("alpha", alphaPort, new() { ["Probe:Secret"] = "alpha's" }),
            Probe("beta", betaPort),
        ]);
        await host.StartAsync(Token);

        try
        {
            Assert.Equal("alpha's", await GetAsync(alphaPort, "/secret"));
            Assert.Equal("none", await GetAsync(betaPort, "/secret"));
        }
        finally
        {
            await host.StopAsync(Token);
        }
    }

    // Whatever a service declares to the others exists before any of them starts sending.
    [Fact]
    public async Task EveryService_IsBuilt_BeforeAnyStarts()
    {
        var events = new ConcurrentQueue<string>();
        await using var host = SingleProcessHost.Build(
            [],
            [Probe("alpha", FreePort(), events: events), Probe("beta", FreePort(), events: events)],
            (services, configuration) => events.Enqueue($"composed {configuration["Bitwarden:ServiceName"]}"));
        await host.StartAsync(Token);
        await host.StopAsync(Token);

        var order = events.ToList();
        Assert.Equal(["composed alpha", "composed beta"], order.Take(2));
        Assert.Equal(["started alpha", "started beta"], order.Skip(2).Take(2).Order());
    }

    // The callback runs after the service's own registrations and its packages' extensions, so it can see and share
    // what either registered.
    [Fact]
    public async Task Compose_SeesEachServicesOwnRegistrationsAndItsExtensions()
    {
        var seen = new ConcurrentQueue<string>();
        await using var host = SingleProcessHost.Build(
            [],
            [Probe("alpha", FreePort())],
            (services, _) =>
            {
                if (services.Any(descriptor => descriptor.ServiceType == typeof(Marker)))
                {
                    seen.Enqueue("marker");
                }

                if (services.Any(descriptor => descriptor.ServiceType == typeof(ServiceExtensionsTests.Applied)))
                {
                    seen.Enqueue("extension");
                }
            });

        Assert.Equal(["marker", "extension"], seen);
    }

    // The host's settings for a service win over the service's own sources, as a deployment's do.
    [Fact]
    public async Task SettingsTheHostGivesAService_WinOverTheServicesOwnSources()
    {
        var port = FreePort();
        var alpha = new SingleProcessService(
            new ProbeService(
                "alpha", new ConcurrentQueue<string>(), false, ownSettings: new() { ["Probe:Secret"] = "the service's" }),
            settings => settings.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["urls"] = $"http://127.0.0.1:{port}",
                ["Probe:Secret"] = "the host's",
            }));
        await using var host = SingleProcessHost.Build([], [alpha]);
        await host.StartAsync(Token);

        try
        {
            Assert.Equal("the host's", await GetAsync(port, "/secret"));
        }
        finally
        {
            await host.StopAsync(Token);
        }
    }

    // A service made self-hosted only by the host's settings for it still takes its appsettings.SelfHosted.json.
    [Fact]
    public async Task AServiceSelfHostedByTheHostsSettings_TakesItsSelfHostedSettings()
    {
        var port = FreePort();
        var root = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "appsettings.SelfHosted.json"), """{ "Probe": { "Secret": "self-hosted" } }""");
            var alpha = new SingleProcessService(
                new ProbeService("alpha", new ConcurrentQueue<string>(), false, contentRoot: root.FullName),
                settings => settings.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["urls"] = $"http://127.0.0.1:{port}",
                    ["globalSettings:selfHosted"] = "true",
                }));
            await using var host = SingleProcessHost.Build([], [alpha]);
            await host.StartAsync(Token);

            try
            {
                Assert.Equal("self-hosted", await GetAsync(port, "/secret"));
            }
            finally
            {
                await host.StopAsync(Token);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // A service's lifetime is the host's to manage: it neither handles the process's signals nor stops the process.
    [Fact]
    public async Task EachService_HasTheHostsLifetime()
    {
        var alpha = Probe("alpha", FreePort());
        await using var host = SingleProcessHost.Build([], [alpha]);
        await host.StartAsync(Token);
        await host.StopAsync(Token);

        Assert.Equal("ServiceLifetime", ((ProbeService)alpha.Service).HostLifetime?.GetType().Name);
    }

    // A service's server reports the service's own addresses, which its own checks read, such as the refusal of plain
    // listeners. Named endpoints, which the hosting layer doesn't copy into the server's addresses as it does urls.
    [Fact]
    public async Task EachServicesServer_ReportsItsOwnAddresses()
    {
        var port = FreePort();
        await using var host = SingleProcessHost.Build([], [
            Probe("alpha", port: null, new() { ["Kestrel:Endpoints:main:Url"] = $"http://127.0.0.1:{port}" }),
        ]);
        await host.StartAsync(Token);

        try
        {
            Assert.Equal($"http://127.0.0.1:{port}", await GetAsync(port, "/addresses"));
        }
        finally
        {
            await host.StopAsync(Token);
        }
    }

    // The web server stops before the services, so no request reaches a service that is stopping.
    [Fact]
    public async Task Stop_StopsTheWebServerBeforeTheServices()
    {
        var events = new ConcurrentQueue<string>();
        var port = FreePort();
        await using var host = SingleProcessHost.Build([], [Probe("alpha", port, events: events, checkPortOnStop: port)]);
        await host.StartAsync(Token);

        await host.StopAsync(Token);

        Assert.DoesNotContain("alpha's port was open when it stopped", events);
        Assert.Contains("alpha's port was closed when it stopped", events);
    }

    // A request still open when the shutdown timeout ends is cut off, so stopping ends.
    [Fact]
    public async Task Stop_WithARequestOpen_EndsAtTheShutdownTimeout()
    {
        var events = new ConcurrentQueue<string>();
        var port = FreePort();
        await using var host = SingleProcessHost.Build(["--shutdownTimeoutSeconds=1"], [Probe("alpha", port, events: events)]);
        await host.StartAsync(Token);
        using var client = new HttpClient();
        var open = client.GetAsync(new Uri($"http://127.0.0.1:{port}/hang"), Token);
        await WaitUntilAsync(() => events.Contains("alpha holds a request open"));

        await host.StopAsync(Token).WaitAsync(TimeSpan.FromSeconds(15), Token);

        await Assert.ThrowsAnyAsync<Exception>(() => open);
    }

    // A caller's cancellation cuts off open requests at once, before the shutdown timeout.
    [Fact]
    public async Task Stop_Cancelled_CutsOffOpenRequests()
    {
        var events = new ConcurrentQueue<string>();
        var port = FreePort();
        await using var host = SingleProcessHost.Build([], [Probe("alpha", port, events: events)]);
        await host.StartAsync(Token);
        using var client = new HttpClient();
        var open = client.GetAsync(new Uri($"http://127.0.0.1:{port}/hang"), Token);
        await WaitUntilAsync(() => events.Contains("alpha holds a request open"));

        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await host.StopAsync(cancelled.Token).WaitAsync(TimeSpan.FromSeconds(15), Token);

        await Assert.ThrowsAnyAsync<Exception>(() => open);
    }

    // A service that fails to start stops every service already started, and the host fails with its error.
    [Fact]
    public async Task AServiceThatFailsToStart_StopsTheOthers()
    {
        var events = new ConcurrentQueue<string>();
        await using var host = SingleProcessHost.Build([], [
            Probe("alpha", FreePort(), events: events),
            Probe("beta", FreePort(), events: events, failToStart: true),
        ]);

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Token));

        Assert.Equal("beta failed to start, as scripted.", failed.Message);
        Assert.Contains("stopped alpha", events);
    }

    // A service failing to start while another holds a request open still fails the host, at the shutdown timeout.
    [Fact]
    public async Task AServiceThatFailsToStart_WithARequestOpen_FailsAtTheShutdownTimeout()
    {
        var events = new ConcurrentQueue<string>();
        var alphaPort = FreePort();
        await using var host = SingleProcessHost.Build(["--shutdownTimeoutSeconds=1"], [
            Probe("alpha", alphaPort, events: events),
            Probe("beta", FreePort(), events: events, failToStartOnceSeen: "alpha holds a request open"),
        ]);

        var starting = host.StartAsync(Token);
        await WaitUntilAsync(() => events.Contains("started alpha"));
        using var client = new HttpClient();
        var open = client.GetAsync(new Uri($"http://127.0.0.1:{alphaPort}/hang"), Token);

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(() => starting.WaitAsync(TimeSpan.FromSeconds(15), Token));

        Assert.Equal("beta failed to start, as scripted.", failed.Message);
        await Assert.ThrowsAnyAsync<Exception>(() => open);
    }

    // A service that stops on its own stops the host, and with it every other service.
    [Fact]
    public async Task AServiceThatStops_StopsTheHost()
    {
        var events = new ConcurrentQueue<string>();
        var alpha = Probe("alpha", FreePort(), events: events);
        await using var host = SingleProcessHost.Build([], [alpha, Probe("beta", FreePort(), events: events)]);

        var running = host.RunAsync(Token);
        await WaitUntilAsync(() => events.Contains("started alpha") && events.Contains("started beta"));
        ((ProbeService)alpha.Service).Lifetime!.StopApplication();

        await running.WaitAsync(TimeSpan.FromSeconds(20), Token);
        Assert.Contains("stopped beta", events);
    }

    // Each HTTPS port answers with its own service's certificate: one given as Tls:ServerCertificate, one as files.
    [Fact]
    public async Task EachHttpsPort_PresentsItsOwnServicesCertificate()
    {
        var (alphaPort, betaPort) = (FreePort(), FreePort());
        using var alphaCertificate = SelfSigned("alpha");
        using var betaCertificate = SelfSigned("beta");
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "beta.crt"), betaCertificate.ExportCertificatePem());
            File.WriteAllText(Path.Combine(directory.FullName, "beta.key"), betaCertificate.GetECDsaPrivateKey()!.ExportPkcs8PrivateKeyPem());
            var alpha = new SingleProcessService(new ProbeService("alpha", new ConcurrentQueue<string>(), false), settings =>
                settings.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["urls"] = $"https://127.0.0.1:{alphaPort}",
                    ["Tls:ServerCertificate"] = Convert.ToBase64String(alphaCertificate.RawData),
                    ["Tls:ServerKey"] = Convert.ToBase64String(alphaCertificate.GetECDsaPrivateKey()!.ExportPkcs8PrivateKey()),
                }));
            var beta = new SingleProcessService(new ProbeService("beta", new ConcurrentQueue<string>(), false), settings =>
                settings.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["urls"] = $"https://127.0.0.1:{betaPort}",
                    ["Kestrel:Certificates:Default:Path"] = Path.Combine(directory.FullName, "beta.crt"),
                    ["Kestrel:Certificates:Default:KeyPath"] = Path.Combine(directory.FullName, "beta.key"),
                }));
            await using var host = SingleProcessHost.Build([], [alpha, beta]);
            await host.StartAsync(Token);

            try
            {
                Assert.Equal(alphaCertificate.Thumbprint, await PresentedThumbprintAsync(alphaPort));
                Assert.Equal(betaCertificate.Thumbprint, await PresentedThumbprintAsync(betaPort));
            }
            finally
            {
                await host.StopAsync(Token);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    // The web server failing to start, here on a port already in use, starts no service.
    [Fact]
    public async Task TheWebServerFailingToStart_StartsNoService()
    {
        var events = new ConcurrentQueue<string>();
        var port = FreePort();
        using var occupied = new TcpListener(IPAddress.Loopback, port);
        occupied.Start();
        await using var host = SingleProcessHost.Build([], [Probe("alpha", port, events: events)]);

        await Assert.ThrowsAnyAsync<IOException>(() => host.StartAsync(Token));

        Assert.DoesNotContain("started alpha", events);
    }

    // A service that calls another as it starts reaches it, as a service checks its credential with the identity
    // service: the web server is up before either starts, and answers 503 for one not yet started.
    [Fact]
    public async Task AServiceThatCallsAnotherAsItStarts_ReachesIt()
    {
        var events = new ConcurrentQueue<string>();
        var betaPort = FreePort();
        await using var host = SingleProcessHost.Build([], [
            Probe("alpha", FreePort(), events: events, callOnStart: betaPort),
            Probe("beta", betaPort, events: events),
        ]);

        await host.StartAsync(Token).WaitAsync(TimeSpan.FromSeconds(20), Token);

        try
        {
            Assert.Contains("alpha reached beta", events);
        }
        finally
        {
            await host.StopAsync(Token);
        }
    }

    // A certificate in the content root's appsettings files, which every service in the process reads, is refused; one
    // the service's own configuration adds is taken.
    [Theory]
    [InlineData("appsettings.json", false)]
    [InlineData("appsettings.SelfHosted.json", false)]
    [InlineData(null, true)]
    public async Task Build_TakesACertificateOnlyFromTheServicesOwnSettings(string? sharedFile, bool taken)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var certificate = """{ "Kestrel": { "Certificates": { "Default": { "Path": "/certs/alpha.crt" } } } }""";
            if (sharedFile is not null)
            {
                File.WriteAllText(Path.Combine(root.FullName, sharedFile), certificate);
            }

            var own = sharedFile is null ? new Dictionary<string, string?> { ["Kestrel:Certificates:Default:Path"] = "/certs/alpha.crt" } : null;
            var alpha = new SingleProcessService(
                new ProbeService("alpha", new ConcurrentQueue<string>(), false, ownSettings: own, contentRoot: root.FullName),
                settings => settings.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["urls"] = $"https://127.0.0.1:{FreePort()}",
                    ["globalSettings:selfHosted"] = "true",
                }));

            var build = () => SingleProcessHost.Build([], [alpha]);

            if (taken)
            {
                await using var host = build();
            }
            else
            {
                var refused = Assert.Throws<InvalidOperationException>(() => build());
                Assert.Contains("from 'Kestrel:Certificates:Default' in settings every service", refused.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Build_WithTheSameServiceTwice_IsRefused()
    {
        var refused = Assert.Throws<ArgumentException>(() =>
            SingleProcessHost.Build([], [Probe("alpha", FreePort()), Probe("alpha", FreePort())]));

        Assert.Equal("The service 'alpha' is given more than once. (Parameter 'services')", refused.Message);
    }

    [Fact]
    public void Build_WithTwoServicesOnOnePort_IsRefused()
    {
        var port = FreePort();

        var refused = Assert.Throws<InvalidOperationException>(() =>
            SingleProcessHost.Build([], [Probe("alpha", port), Probe("beta", port)]));

        Assert.Equal(
            $"The service 'beta' listens on port {port}, which another service in this process already listens on. "
            + "Give each service its own port.",
            refused.Message);
    }

    // A service built before another is refused is disposed of, not left holding what it opened.
    [Fact]
    public void Build_Refused_DisposesTheServicesAlreadyBuilt()
    {
        var events = new ConcurrentQueue<string>();

        Assert.Throws<InvalidOperationException>(() =>
            SingleProcessHost.Build([], [Probe("alpha", FreePort(), events: events), Probe("beta", port: null)]));

        Assert.Contains("disposed alpha", events);
    }

    [Fact]
    public void Build_WithAServiceListeningNowhere_IsRefused()
    {
        var refused = Assert.Throws<InvalidOperationException>(() =>
            SingleProcessHost.Build([], [Probe("alpha", port: null)]));

        Assert.Equal(
            "The service 'alpha' listens on no address. Set its 'urls' setting, for example 'https://+:5001', in its "
            + "own settings.",
            refused.Message);
    }

    private static SingleProcessService Probe(
        string name, int? port, Dictionary<string, string?>? settings = null, ConcurrentQueue<string>? events = null,
        bool failToStart = false, int? checkPortOnStop = null, int? callOnStart = null, string? failToStartOnceSeen = null)
    {
        var all = new Dictionary<string, string?>(settings ?? []);
        if (port is { } listening)
        {
            all["urls"] = $"http://127.0.0.1:{listening}";
        }

        return new SingleProcessService(
            new ProbeService(name, events ?? new ConcurrentQueue<string>(), failToStart, checkPortOnStop: checkPortOnStop, callOnStart: callOnStart,
                failToStartOnceSeen: failToStartOnceSeen),
            configuration => configuration.AddInMemoryCollection(all));
    }

    private static async Task<string> GetAsync(int port, string path)
    {
        using var client = new HttpClient();
        return await client.GetStringAsync(new Uri($"http://127.0.0.1:{port}{path}"), Token);
    }

    private static async Task<string?> PresentedThumbprintAsync(int port)
    {
        string? presented = null;
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
            {
                presented = certificate?.Thumbprint;
                return true;
            },
        };
        using var client = new HttpClient(handler);
        await client.GetStringAsync(new Uri($"https://127.0.0.1:{port}/whoami"), Token);
        return presented;
    }

    private static X509Certificate2 SelfSigned(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition never held.");
            await Task.Delay(50, Token);
        }
    }

    /// <summary>
    /// A type every probe registers, each with its own name.
    /// </summary>
    public sealed record Marker(string Name);

    private sealed class ProbeService(
        string name, ConcurrentQueue<string> events, bool failToStart, Dictionary<string, string?>? ownSettings = null,
        string? contentRoot = null, int? checkPortOnStop = null, int? callOnStart = null, string? failToStartOnceSeen = null)
        : Service(name, name, [])
    {
        public IHostApplicationLifetime? Lifetime { get; private set; }

        public IHostLifetime? HostLifetime { get; private set; }

        protected override WebApplicationBuilder CreateBuilder() =>
            WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = contentRoot });

        protected override void ConfigureConfiguration(IConfigurationManager configuration)
        {
            if (ownSettings is not null)
            {
                configuration.AddInMemoryCollection(ownSettings);
            }
        }

        protected override void ConfigureServices(IServiceCollection services)
        {
            services.AddSingleton(new Marker(ServiceIdentifier));
            services.AddSingleton<ILoggerProvider>(_ => new DisposalRecorder(ServiceIdentifier, events));
            services.AddHostedService(provider =>
            {
                HostLifetime = provider.GetRequiredService<IHostLifetime>();
                return new Recorder(
                    ServiceIdentifier, events, failToStart, checkPortOnStop, callOnStart, failToStartOnceSeen,
                    provider.GetRequiredService<IHostApplicationLifetime>(), lifetime => Lifetime = lifetime);
            });
        }

        protected override void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet("/whoami", (Marker marker) => marker.Name).AllowAnonymous();
            endpoints.MapGet("/secret", (IConfiguration configuration) => configuration["Probe:Secret"] ?? "none")
                .AllowAnonymous();
            endpoints.MapGet("/addresses", (IServer server) =>
                string.Join(';', server.Features.Get<IServerAddressesFeature>()!.Addresses)).AllowAnonymous();
            endpoints.MapGet("/hang", async (HttpContext context) =>
            {
                events.Enqueue($"{ServiceIdentifier} holds a request open");
                await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted);
            }).AllowAnonymous();
        }
    }

    private sealed class DisposalRecorder(string name, ConcurrentQueue<string> events) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Dispose() => events.Enqueue($"disposed {name}");
    }

    private sealed class Recorder(
        string name, ConcurrentQueue<string> events, bool failToStart, int? checkPortOnStop, int? callOnStart,
        string? failToStartOnceSeen, IHostApplicationLifetime lifetime, Action<IHostApplicationLifetime> expose)
        : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            if (failToStartOnceSeen is { } seen)
            {
                while (!events.Contains(seen))
                {
                    await Task.Delay(50, cancellationToken);
                }

                throw new InvalidOperationException($"{name} failed to start, as scripted.");
            }

            if (failToStart)
            {
                throw new InvalidOperationException($"{name} failed to start, as scripted.");
            }

            if (callOnStart is { } port)
            {
                events.Enqueue($"{name} reached {await CallAsync(port, cancellationToken)}");
            }

            expose(lifetime);
            events.Enqueue($"started {name}");
        }

        // Asks the service on the port who it is, again while it answers 503 or isn't listening, for ten seconds.
        private static async Task<string> CallAsync(int port, CancellationToken cancellationToken)
        {
            using var client = new HttpClient();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (true)
            {
                try
                {
                    using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{port}/whoami"), cancellationToken);
                    if (response.StatusCode != HttpStatusCode.ServiceUnavailable || DateTime.UtcNow > deadline)
                    {
                        response.EnsureSuccessStatusCode();
                        return await response.Content.ReadAsStringAsync(cancellationToken);
                    }
                }
                catch (HttpRequestException) when (DateTime.UtcNow < deadline)
                {
                }

                await Task.Delay(50, cancellationToken);
            }
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            if (checkPortOnStop is { } port)
            {
                using var client = new TcpClient();
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
                    events.Enqueue($"{name}'s port was open when it stopped");
                }
                catch (SocketException)
                {
                    events.Enqueue($"{name}'s port was closed when it stopped");
                }
            }

            events.Enqueue($"stopped {name}");
        }
    }
}
