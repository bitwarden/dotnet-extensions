using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// What a client says about itself: its device type by number or name, header before claim; its device, claim before
/// header; its version, and whether it is a prerelease.
/// </summary>
public sealed class ClientHeadersTests
{
    private static HttpContext Request(params (string Name, string Value)[] headers)
    {
        var http = new DefaultHttpContext();
        foreach (var (name, value) in headers)
        {
            http.Request.Headers[name] = value;
        }

        return http;
    }

    private static ClaimsPrincipal Session(params Claim[] claims) => new(new ClaimsIdentity(claims, "Bearer"));

    // Every name the clients send, each its own case, so a wrong row in the table fails on its own.
    [Theory]
    [InlineData("Android", 0)]
    [InlineData("iOS", 1)]
    [InlineData("ChromeExtension", 2)]
    [InlineData("FirefoxExtension", 3)]
    [InlineData("OperaExtension", 4)]
    [InlineData("EdgeExtension", 5)]
    [InlineData("WindowsDesktop", 6)]
    [InlineData("MacOsDesktop", 7)]
    [InlineData("LinuxDesktop", 8)]
    [InlineData("ChromeBrowser", 9)]
    [InlineData("FirefoxBrowser", 10)]
    [InlineData("OperaBrowser", 11)]
    [InlineData("EdgeBrowser", 12)]
    [InlineData("IEBrowser", 13)]
    [InlineData("UnknownBrowser", 14)]
    [InlineData("AndroidAmazon", 15)]
    [InlineData("UWP", 16)]
    [InlineData("SafariBrowser", 17)]
    [InlineData("VivaldiBrowser", 18)]
    [InlineData("VivaldiExtension", 19)]
    [InlineData("SafariExtension", 20)]
    [InlineData("SDK", 21)]
    [InlineData("Server", 22)]
    [InlineData("WindowsCLI", 23)]
    [InlineData("MacOsCLI", 24)]
    [InlineData("LinuxCLI", 25)]
    [InlineData("DuckDuckGoBrowser", 26)]
    [InlineData("DuckDuckGoExtension", 27)]
    public void DeviceTypeNumber_AName_IsItsNumber(string name, byte number)
    {
        Assert.Equal(number, ClientHeaders.DeviceTypeNumber(name));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("9", 9)]
    [InlineData("255", 255)]
    public void DeviceTypeNumber_ANumber_IsItself(string value, byte number)
    {
        Assert.Equal(number, ClientHeaders.DeviceTypeNumber(value));
    }

    // Names match exactly, and a number must fit a byte.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("chromebrowser")]
    [InlineData("Chrome")]
    [InlineData("256")]
    [InlineData("-1")]
    public void DeviceTypeNumber_AnythingElse_IsNull(string? value)
    {
        Assert.Null(ClientHeaders.DeviceTypeNumber(value));
    }

    [Fact]
    public void DeviceType_TheHeader_IsReadBeforeTheClaim()
    {
        var http = Request(("Device-Type", "ChromeBrowser"));

        Assert.Equal("9", ClientHeaders.DeviceType(http, Session(new Claim("devicetype", "1"))));
    }

    [Fact]
    public void DeviceType_WithNoHeader_IsTheSessionsClaim()
    {
        Assert.Equal("1", ClientHeaders.DeviceType(Request(), Session(new Claim("devicetype", "iOS"))));
    }

    [Fact]
    public void DeviceType_AHeaderThatIsNoDeviceType_FallsBackToTheClaim()
    {
        var http = Request(("Device-Type", "Chrome"));

        Assert.Equal("6", ClientHeaders.DeviceType(http, Session(new Claim("devicetype", "6"))));
    }

    [Fact]
    public void DeviceType_NeitherHeaderNorClaim_IsNull()
    {
        Assert.Null(ClientHeaders.DeviceType(Request(), session: null));
    }

    [Fact]
    public void DeviceIdentifier_TheSessionsClaim_IsReadBeforeTheHeader()
    {
        var http = Request(("Device-Identifier", "from-the-header"));

        Assert.Equal("from-the-claim", ClientHeaders.DeviceIdentifier(http, Session(new Claim("device", "from-the-claim"))));
    }

    [Fact]
    public void DeviceIdentifier_WithNoClaim_IsTheHeader()
    {
        var http = Request(("Device-Identifier", "from-the-header"));

        Assert.Equal("from-the-header", ClientHeaders.DeviceIdentifier(http, session: null));
    }

    [Fact]
    public void DeviceIdentifier_AValueTheContextHeaderRefuses_IsNull()
    {
        var http = Request(("Device-Identifier", "not an identifier"));

        Assert.Null(ClientHeaders.DeviceIdentifier(http, session: null));
    }

    [Theory]
    [InlineData("2024.12.0", "2024.12.0")]
    [InlineData("2024.012.0", "2024.12.0")]
    public void ClientVersion_AVersion_IsWrittenAsVersionWritesIt(string header, string version)
    {
        Assert.Equal(version, ClientHeaders.ClientVersion(Request(("Bitwarden-Client-Version", header))));
    }

    [Theory]
    [InlineData("v2024.12.0")]
    [InlineData("2024")]
    public void ClientVersion_AnythingElse_IsNull(string header)
    {
        Assert.Null(ClientHeaders.ClientVersion(Request(("Bitwarden-Client-Version", header))));
    }

    [Fact]
    public void IsPrerelease_OneAlongsideAVersion_IsTrue()
    {
        Assert.True(ClientHeaders.IsPrerelease(Request(("Bitwarden-Client-Version", "2024.12.0"), ("Is-Prerelease", "1"))));
    }

    [Fact]
    public void IsPrerelease_WithoutAVersion_IsFalse()
    {
        Assert.False(ClientHeaders.IsPrerelease(Request(("Is-Prerelease", "1"))));
    }

    [Fact]
    public void IsPrerelease_AnythingButOne_IsFalse()
    {
        Assert.False(ClientHeaders.IsPrerelease(Request(("Bitwarden-Client-Version", "2024.12.0"), ("Is-Prerelease", "true"))));
    }
}
