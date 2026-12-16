using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Bitwarden.Server.Sdk.Service.SingleProcess;
using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Service.Tests.SingleProcess;

/// <summary>
/// Each HTTPS endpoint gets its own service's certificate, chosen as the service's own server chooses it: the
/// endpoint's own, else <c>Tls:ServerCertificate</c>, else <c>Kestrel:Certificates:Default</c>; never another's.
/// </summary>
public sealed class ListenersTests
{
    [Fact]
    public void AnHttpsUrl_WithADefaultCertificate_GetsThatCertificate()
    {
        var listeners = Add(new()
        {
            ["urls"] = "https://+:5001",
            ["Kestrel:Certificates:Default:Path"] = "/certs/alpha.crt",
            ["Kestrel:Certificates:Default:KeyPath"] = "/certs/alpha.key",
        });

        Assert.Equal("https://+:5001", listeners.Settings["Kestrel:Endpoints:alpha-0:Url"]);
        Assert.Equal("/certs/alpha.crt", listeners.Settings["Kestrel:Endpoints:alpha-0:Certificate:Path"]);
        Assert.Equal("/certs/alpha.key", listeners.Settings["Kestrel:Endpoints:alpha-0:Certificate:KeyPath"]);
        Assert.Empty(listeners.Certificates);
    }

    [Fact]
    public void TlsServerCertificate_WinsOverTheDefaultCertificate()
    {
        var (certificate, key) = ServerSettings();

        var listeners = Add(new()
        {
            ["urls"] = "https://+:5001",
            ["Tls:ServerCertificate"] = certificate,
            ["Tls:ServerKey"] = key,
            ["Kestrel:Certificates:Default:Path"] = "/certs/other.crt",
        });

        Assert.Equal(Convert.FromBase64String(certificate), listeners.Certificates["alpha-0"].RawData);
        Assert.DoesNotContain("Kestrel:Endpoints:alpha-0:Certificate:Path", listeners.Settings.Keys);
    }

    [Fact]
    public void ANamedEndpoint_KeepsItsOwnCertificate()
    {
        var (certificate, key) = ServerSettings();

        var listeners = Add(new()
        {
            ["Kestrel:Endpoints:Public:Url"] = "https://+:5001",
            ["Kestrel:Endpoints:Public:Certificate:Path"] = "/certs/public.crt",
            ["Tls:ServerCertificate"] = certificate,
            ["Tls:ServerKey"] = key,
        });

        Assert.Equal("/certs/public.crt", listeners.Settings["Kestrel:Endpoints:alpha-Public:Certificate:Path"]);
        Assert.Empty(listeners.Certificates);
    }

    [Fact]
    public void HttpsPorts_BecomeEndpoints()
    {
        var listeners = Add(new()
        {
            ["https_ports"] = "5443",
            ["Kestrel:Certificates:Default:Path"] = "/certs/alpha.crt",
        });

        Assert.Equal("https://*:5443", listeners.Settings["Kestrel:Endpoints:alpha-0:Url"]);
    }

    [Fact]
    public void APlainUrl_NeedsNoCertificate()
    {
        var listeners = Add(new() { ["urls"] = "http://127.0.0.1:5001" });

        Assert.DoesNotContain(listeners.Settings.Keys, key => key.Contains("Certificate", StringComparison.Ordinal));
    }

    // Never a development certificate, which would answer as some other party.
    [Fact]
    public void AnHttpsUrl_WithNoCertificate_IsRefused()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Add(new() { ["urls"] = "https://+:5001" }));

        Assert.Equal(
            "The service 'alpha' listens on 'https://+:5001' with no certificate of its own. Set its "
            + "'Tls:ServerCertificate' and 'Tls:ServerKey', or its 'Kestrel:Certificates:Default:Path', in its own "
            + "settings.",
            refused.Message);
    }

    [Fact]
    public void AnAddressThatIsNoAddress_IsRefused()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Add(new() { ["urls"] = "nowhere" }));

        Assert.Equal("The service 'alpha' listens on 'nowhere', which isn't an address. Give it as 'https://+:5001'.", refused.Message);
    }

    // Port 0 is picked only when the web server starts, so no request on it could be told apart as this service's.
    [Fact]
    public void PortZero_IsRefused()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Add(new() { ["urls"] = "http://127.0.0.1:0" }));

        Assert.Equal(
            "The service 'alpha' listens on 'http://127.0.0.1:0', on port 0, which picks a port only when the web "
            + "server starts. Give the service a fixed port, for example 'https://+:5001'.",
            refused.Message);
    }

    private static Listeners Add(Dictionary<string, string?> settings)
    {
        var listeners = new Listeners();
        listeners.Add(
            "alpha",
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            new ServiceServer([]),
            []);
        return listeners;
    }

    private static (string Certificate, string Key) ServerSettings()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return (Convert.ToBase64String(made.RawData), Convert.ToBase64String(key.ExportPkcs8PrivateKey()));
    }
}
