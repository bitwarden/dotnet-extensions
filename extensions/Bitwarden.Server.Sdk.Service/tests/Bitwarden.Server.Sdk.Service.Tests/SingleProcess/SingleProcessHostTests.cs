using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Bitwarden.Server.Sdk.Service.SingleProcess;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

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
            await host.StopAsync();
        }
    }

    // A service reads only its own settings: the process environment holds none of them.
    [Fact]
    public async Task EachService_SeesOnlyItsOwnSettings()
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
            await host.StopAsync();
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
        await host.StopAsync();

        var order = events.ToList();
        Assert.Equal(["composed alpha", "composed beta"], order.Take(2));
        Assert.Equal(["started alpha", "started beta"], order.Skip(2).Take(2).Order());
    }

    // The callback runs after the service's own registrations, so it can see and share what the service registered.
    [Fact]
    public async Task Compose_SeesEachServicesOwnRegistrations()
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
            });

        Assert.Equal(["marker"], seen);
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
                await host.StopAsync();
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    // The web server failing to start, here on a port already in use, stops every service that started.
    [Fact]
    public async Task TheWebServerFailingToStart_StopsEveryService()
    {
        var events = new ConcurrentQueue<string>();
        var port = FreePort();
        using var occupied = new TcpListener(IPAddress.Loopback, port);
        occupied.Start();
        await using var host = SingleProcessHost.Build([], [Probe("alpha", port, events: events)]);

        await Assert.ThrowsAnyAsync<IOException>(() => host.StartAsync(Token));

        Assert.Equal(["started alpha", "stopped alpha"], events);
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
        bool failToStart = false)
    {
        var all = new Dictionary<string, string?>(settings ?? []);
        if (port is { } listening)
        {
            all["urls"] = $"http://127.0.0.1:{listening}";
        }

        return new SingleProcessService(
            new ProbeService(name, events ?? new ConcurrentQueue<string>(), failToStart),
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

    private sealed class ProbeService(string name, ConcurrentQueue<string> events, bool failToStart)
        : Service(name, name, [])
    {
        public IHostApplicationLifetime? Lifetime { get; private set; }

        protected override WebApplicationBuilder CreateBuilder() =>
            WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });

        protected override void ConfigureServices(IServiceCollection services)
        {
            services.AddSingleton(new Marker(ServiceIdentifier));
            services.AddHostedService(provider => new Recorder(
                ServiceIdentifier, events, failToStart, provider.GetRequiredService<IHostApplicationLifetime>(), lifetime => Lifetime = lifetime));
        }

        protected override void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet("/whoami", (Marker marker) => marker.Name).AllowAnonymous();
            endpoints.MapGet("/secret", (IConfiguration configuration) => configuration["Probe:Secret"] ?? "none")
                .AllowAnonymous();
        }
    }

    private sealed class Recorder(
        string name, ConcurrentQueue<string> events, bool failToStart, IHostApplicationLifetime lifetime,
        Action<IHostApplicationLifetime> expose) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (failToStart)
            {
                throw new InvalidOperationException($"{name} failed to start, as scripted.");
            }

            expose(lifetime);
            events.Enqueue($"started {name}");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            events.Enqueue($"stopped {name}");
            return Task.CompletedTask;
        }
    }
}
