using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

public sealed class ForwardedClientAddressTests
{
    private static readonly IPAddress Proxy = IPAddress.Parse("172.18.0.9");
    private static readonly IPAddress Browser = IPAddress.Parse("203.0.113.9");

    [Fact]
    public async Task FromLoopback_TheForwardedAddressIsTheClients()
    {
        var actual = await AddressSeenByPipelineAsync(IPAddress.Loopback, "203.0.113.9", Proxies());

        Assert.Equal(Browser, actual);
    }

    [Fact]
    public async Task FromAKnownProxyByName_TheLastForwardedAddressIsTheClients()
    {
        var actual = await AddressSeenByPipelineAsync(Proxy, "198.51.100.66, 203.0.113.9", Proxies(knownProxies: "proxy"));

        Assert.Equal(Browser, actual);
    }

    [Fact]
    public async Task FromAKnownProxyByAddressOrNetwork_TheForwardedAddressIsTheClients()
    {
        Assert.Equal(Browser, await AddressSeenByPipelineAsync(Proxy, "203.0.113.9", Proxies(knownProxies: "172.18.0.9")));
        Assert.Equal(Browser, await AddressSeenByPipelineAsync(Proxy, "203.0.113.9", Proxies(knownNetworks: "172.18.0.0/16")));
    }

    [Fact]
    public async Task FromAnyoneElse_TheHeaderIsIgnored()
    {
        var stranger = IPAddress.Parse("192.0.2.10");

        var actual = await AddressSeenByPipelineAsync(stranger, "203.0.113.9", Proxies(knownProxies: "proxy", knownNetworks: "172.18.0.0/16"));

        Assert.Equal(stranger, actual);
    }

    [Fact]
    public async Task WithNoForwardedAddress_TheConnectionsIsKept()
    {
        var actual = await AddressSeenByPipelineAsync(Proxy, null, Proxies(knownProxies: "proxy"));

        Assert.Equal(Proxy, actual);
    }

    [Theory]
    [InlineData("<script>")]
    [InlineData("203.0.113.9, unknown")]
    public async Task AForwardedAddressThatIsNotOne_IsNotTaken(string forwarded)
    {
        var actual = await AddressSeenByPipelineAsync(Proxy, forwarded, Proxies(knownProxies: "proxy"));

        Assert.Equal(Proxy, actual);
    }

    [Theory]
    [InlineData("203.0.113.9:51234", "203.0.113.9")]
    [InlineData("[2001:db8::7]:443", "2001:db8::7")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9")]
    public async Task AForwardedAddress_WithAPortOrCarriedInIPv6_IsTheAddress(string forwarded, string expected)
    {
        var actual = await AddressSeenByPipelineAsync(Proxy, forwarded, Proxies(knownProxies: "proxy"));

        Assert.Equal(IPAddress.Parse(expected), actual);
    }

    // The scheme too, from X-Forwarded-Proto: behind a proxy that terminates TLS the
    // request is https, so a SameAsRequest cookie is Secure.
    [Theory]
    [InlineData("https", "https")]
    [InlineData("HTTPS", "https")]
    [InlineData("http", "http")]
    [InlineData("http, https", "https")]
    public async Task FromAKnownProxy_TheForwardedSchemeIsTheRequests(string forwarded, string expected)
    {
        Assert.Equal(expected, await SchemeSeenByPipelineAsync(Proxy, forwarded, Proxies(knownProxies: "proxy")));
        Assert.Equal(expected, await SchemeSeenByPipelineAsync(IPAddress.Loopback, forwarded, Proxies()));
    }

    [Fact]
    public async Task FromAKnownProxy_AForwardedHttp_IsTheRequestsOverAnHttpsConnection()
    {
        Assert.Equal("http", await SchemeSeenByPipelineAsync(Proxy, "http", Proxies(knownProxies: "proxy"), connection: "https"));
    }

    [Fact]
    public async Task FromAnyoneElse_TheForwardedSchemeIsIgnored()
    {
        var stranger = IPAddress.Parse("192.0.2.10");

        Assert.Equal("http", await SchemeSeenByPipelineAsync(stranger, "https", Proxies(knownProxies: "proxy", knownNetworks: "172.18.0.0/16")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ftp")]
    [InlineData("https, javascript")]
    [InlineData("<script>")]
    public async Task AForwardedSchemeThatIsNotHttpOrHttps_IsNotTaken(string? forwarded)
    {
        Assert.Equal("http", await SchemeSeenByPipelineAsync(Proxy, forwarded, Proxies(knownProxies: "proxy")));
    }

    [Fact]
    public async Task AProxyThatCouldNotBeFound_IsLookedForAgainLater()
    {
        var time = new Clock();
        var found = false;
        var proxies = new TrustedProxies(
            Configuration(knownProxies: "proxy", knownNetworks: null),
            time,
            (_, _) => found ? Task.FromResult(new[] { Proxy }) : throw new System.Net.Sockets.SocketException());

        Assert.False(await proxies.TrustsAsync(Proxy, CancellationToken.None));

        found = true;
        Assert.False(await proxies.TrustsAsync(Proxy, CancellationToken.None));

        time.Now += TrustedProxies.Refresh;
        Assert.True(await proxies.TrustsAsync(Proxy, CancellationToken.None));
    }

    private static TrustedProxies Proxies(string? knownProxies = null, string? knownNetworks = null) =>
        new(
            Configuration(knownProxies, knownNetworks),
            TimeProvider.System,
            (name, _) => Task.FromResult(name == "proxy" ? new[] { Proxy } : Array.Empty<IPAddress>()));

    private static IConfiguration Configuration(string? knownProxies, string? knownNetworks) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{TrustedProxies.Section}:KnownProxies"] = knownProxies,
                [$"{TrustedProxies.Section}:KnownNetworks"] = knownNetworks,
            })
            .Build();

    private static async Task<IPAddress?> AddressSeenByPipelineAsync(IPAddress peer, string? forwarded, TrustedProxies proxies)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = peer;
        if (forwarded is not null)
        {
            http.Request.Headers[ForwardedClientAddress.ForwardedFor] = forwarded;
        }

        IPAddress? seen = null;
        var middleware = new ForwardedClientAddress(
            context =>
            {
                seen = context.Connection.RemoteIpAddress;
                return Task.CompletedTask;
            },
            proxies);

        await middleware.InvokeAsync(http);

        return seen;
    }

    private static async Task<string?> SchemeSeenByPipelineAsync(IPAddress peer, string? forwarded, TrustedProxies proxies, string connection = "http")
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = peer;
        http.Request.Scheme = connection;
        if (forwarded is not null)
        {
            http.Request.Headers[ForwardedClientAddress.ForwardedProto] = forwarded;
        }

        string? seen = null;
        var middleware = new ForwardedClientAddress(
            context =>
            {
                seen = context.Request.Scheme;
                return Task.CompletedTask;
            },
            proxies);

        await middleware.InvokeAsync(http);

        return seen;
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 10, 16, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
