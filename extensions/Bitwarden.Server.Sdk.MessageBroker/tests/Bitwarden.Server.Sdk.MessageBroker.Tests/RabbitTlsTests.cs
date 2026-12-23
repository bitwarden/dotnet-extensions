using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RabbitMQ.Client.Exceptions;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

/// <summary>
/// An amqps broker whose certificate comes from an internal authority, named in <c>Tls:CertificateAuthorities</c>, which
/// the client trusts in place of the system's roots only with <c>TrustInternalAuthorities</c>.
/// </summary>
public sealed class RabbitTlsTests : IAsyncLifetime
{
    private const string ClientAuthentication = "1.3.6.1.5.5.7.3.2";
    private const string Password = "made-up-test-password";
    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";

    private readonly int _port = FreePort();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rabbit-tls-" + Guid.NewGuid().ToString("N"));
    private readonly List<IHost> _hosts = [];
    private IContainer? _broker;

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            await host.StopAsync();
            host.Dispose();
        }

        if (_broker is not null)
        {
            await _broker.DisposeAsync();
        }

        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task ABrokerWhoseCertificateChainsToTheNamedAuthorityAndNamesItsHost_IsConnected()
    {
        using var authority = Authority("Internal test authority");
        await StartBrokerAsync(authority, "localhost");

        var connection = await ConnectAsync(WriteAuthority(authority), trustInternalAuthorities: true);

        Assert.True(connection.IsOpen);
    }

    [Fact]
    public async Task ABrokerWhoseCertificateChainsToTheNamedAuthorityThroughAnIntermediateItSends_IsConnected()
    {
        using var authority = Authority("Internal test authority");
        using var intermediate = Intermediate(authority, "Internal test intermediate");
        await StartBrokerAsync(intermediate, "localhost", sendIssuer: true);

        var connection = await ConnectAsync(WriteAuthority(authority), trustInternalAuthorities: true);

        Assert.True(connection.IsOpen);
    }

    [Fact]
    public async Task ABrokerWhoseCertificateIsIssuedOnlyForClientAuthentication_IsRefused()
    {
        using var authority = Authority("Internal test authority");
        await StartBrokerAsync(authority, "localhost", usage: ClientAuthentication);

        var refused = await Assert.ThrowsAsync<BrokerUnreachableException>(() => ConnectAsync(WriteAuthority(authority), trustInternalAuthorities: true));

        Assert.IsType<AuthenticationException>(Innermost(refused));
    }

    [Fact]
    public async Task ABrokerWhoseCertificateChainsToAnotherAuthority_IsRefused()
    {
        using var authority = Authority("Internal test authority");
        using var other = Authority("Another authority");
        await StartBrokerAsync(authority, "localhost");

        var refused = await Assert.ThrowsAsync<BrokerUnreachableException>(() => ConnectAsync(WriteAuthority(other), trustInternalAuthorities: true));

        Assert.IsType<AuthenticationException>(Innermost(refused));
    }

    [Fact]
    public async Task ABrokerWhoseCertificateNamesAnotherHost_IsRefused()
    {
        using var authority = Authority("Internal test authority");
        await StartBrokerAsync(authority, "broker.internal");

        var refused = await Assert.ThrowsAsync<BrokerUnreachableException>(() => ConnectAsync(WriteAuthority(authority), trustInternalAuthorities: true));

        Assert.IsType<AuthenticationException>(Innermost(refused));
    }

    [Fact]
    public async Task ABrokerWithAnInternalCertificate_IsCheckedAgainstTheSystemsRoots_WithoutTrustInternalAuthorities()
    {
        using var authority = Authority("Internal test authority");
        await StartBrokerAsync(authority, "localhost");

        var refused = await Assert.ThrowsAsync<BrokerUnreachableException>(() => ConnectAsync(WriteAuthority(authority), trustInternalAuthorities: false));

        Assert.IsType<AuthenticationException>(Innermost(refused));
    }

    [Fact]
    public async Task TrustInternalAuthorities_WithNoAuthorityNamed_StopsTheHostStartingNamingTheSetting()
    {
        var refused = await Assert.ThrowsAsync<OptionsValidationException>(() => StartHostAsync(authorityPath: null));

        Assert.Equal(
            "MessageBroker's TrustInternalAuthorities is set, but Tls:CertificateAuthorities names no authority; name the file holding the authority the broker's certificate chains to.",
            refused.Message);
    }

    [Fact]
    public async Task TrustInternalAuthorities_WithAnAuthorityFileThatDoesNotExist_StopsTheHostStarting()
    {
        var missing = Path.Combine(_directory, "missing.crt");

        var refused = await Assert.ThrowsAsync<OptionsValidationException>(() => StartHostAsync(missing));

        Assert.Equal($"Tls:CertificateAuthorities names '{missing}', which can't be read as PEM certificates.", refused.Message);
    }

    private async Task<RabbitMQ.Client.IConnection> ConnectAsync(string? authorityPath, bool trustInternalAuthorities)
    {
        var host = Host(authorityPath, trustInternalAuthorities);
        _hosts.Add(host);
        return await host.Services.GetRequiredService<RabbitConnection>().GetConnectionAsync(TestContext.Current.CancellationToken);
    }

    private async Task StartHostAsync(string? authorityPath)
    {
        using var host = Host(authorityPath, trustInternalAuthorities: true);
        await host.StartAsync(TestContext.Current.CancellationToken);
    }

    private IHost Host(string? authorityPath, bool trustInternalAuthorities)
    {
        var settings = new Dictionary<string, string?>
        {
            ["RabbitUri"] = $"amqps://bitwarden:{Password}@localhost:{_port}/",
            ["TrustInternalAuthorities"] = trustInternalAuthorities ? "true" : "false",
            ["VerifyTopologyAtStartup"] = "false",
        };
        if (authorityPath is not null)
        {
            settings["Tls:CertificateAuthorities:0"] = authorityPath;
        }

        return new HostBuilder()
            .ConfigureAppConfiguration(builder => builder.AddInMemoryCollection(settings))
            .ConfigureServices(services =>
            {
                services.AddMetrics();
                services.AddPublisher<MyItemPayload, MyItem>("tls");
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();
    }

    private async Task StartBrokerAsync(X509Certificate2 issuer, string serverName, string usage = ServerAuthentication, bool sendIssuer = false)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={serverName}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(serverName);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(usage)], critical: false));
        using var issued = request.Create(issuer, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1), RandomNumberGenerator.GetBytes(16));

        _broker = new ContainerBuilder()
            .WithImage(AmqpTestBroker.Image)
            .WithEnvironment("RABBITMQ_DEFAULT_USER", "bitwarden")
            .WithEnvironment("RABBITMQ_DEFAULT_PASS", Password)
            .WithResourceMapping(Encoding.ASCII.GetBytes(issued.ExportCertificatePem()), "/etc/rabbitmq/tls/server.crt")
            .WithResourceMapping(Encoding.ASCII.GetBytes(issuer.ExportCertificatePem()), "/etc/rabbitmq/tls/issuer.crt")
            .WithResourceMapping(Encoding.ASCII.GetBytes(key.ExportPkcs8PrivateKeyPem()), "/etc/rabbitmq/tls/server.key")
            .WithResourceMapping(
                Encoding.ASCII.GetBytes(
                    $"""
                    listeners.tcp = none
                    listeners.ssl.default = 5671
                    ssl_options.certfile = /etc/rabbitmq/tls/server.crt
                    ssl_options.keyfile = /etc/rabbitmq/tls/server.key
                    {(sendIssuer ? "ssl_options.cacertfile = /etc/rabbitmq/tls/issuer.crt" : "")}
                    ssl_options.verify = verify_none
                    ssl_options.fail_if_no_peer_cert = false

                    """),
                "/etc/rabbitmq/conf.d/90-tls.conf")
            .WithPortBinding(_port, 5671)
            .WithWaitStrategy(AmqpTestBroker.Ready)
            .Build();
        await _broker.StartAsync(TestContext.Current.CancellationToken);
    }

    private string WriteAuthority(X509Certificate2 authority)
    {
        var path = Path.Combine(_directory, $"{authority.Thumbprint}.crt");
        File.WriteAllText(path, authority.ExportCertificatePem());
        return path;
    }

    private static X509Certificate2 Authority(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(2));
    }

    private static X509Certificate2 Intermediate(X509Certificate2 authority, string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        using var issued = request.Create(authority, DateTimeOffset.UtcNow.AddMinutes(-5), authority.NotAfter, RandomNumberGenerator.GetBytes(16));
        return issued.CopyWithPrivateKey(key);
    }

    private static Exception Innermost(Exception exception)
    {
        while (exception.InnerException is { } inner)
        {
            exception = inner;
        }

        return exception;
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
