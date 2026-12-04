using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Features;
using Bitwarden.Server.Sdk.Service.Features;
using Bitwarden.Server.Sdk.Service.Tests.TestHost;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using LdContext = LaunchDarkly.Sdk.Context;

namespace Bitwarden.Server.Sdk.Service.Tests.Features;

/// <summary>
/// Every product service serves <c>GET /api/v1/config</c>; no domain service does.
/// </summary>
/// <remarks>
/// No test here sets <c>Features:LaunchDarkly:SdkKey</c>, so every flag is served from
/// <c>Features:FlagValues</c> through LaunchDarkly's offline test data, and nothing leaves the
/// process.
/// </remarks>
public sealed class ConfigEndpointsTests
{
    private const string Path = "/api/v1/config";

    private static readonly Guid Person = new("c3000000-0000-4000-8000-00000000000c");

    private static readonly Dictionary<string, string?> Configured = new()
    {
        ["Service:Environment:CloudRegion"] = "US",
        ["Service:Environment:Vault"] = "http://web.localhost:8888",
        ["Service:Environment:FillAssistRules"] = "https://rules.example/fill-assist.json",
        ["Service:Settings:DisableUserRegistration"] = "true",
        ["Service:Settings:SuppressOnboardingInterstitials"] = "false",
        ["Features:KnownFlags:0"] = "bool-flag",
        ["Features:KnownFlags:1"] = "int-flag",
        ["Features:KnownFlags:2"] = "string-flag",
        ["Features:KnownFlags:3"] = "known-without-a-value",
        ["Features:FlagValues:bool-flag"] = "true",
        ["Features:FlagValues:int-flag"] = "7",
        ["Features:FlagValues:string-flag"] = "teal",
        ["Features:FlagValues:unknown-flag"] = "true",
    };

    [Fact]
    public async Task GetConfig_Anonymous_ReturnsTheConfigResource()
    {
        await using var service = await SessionHost.StartAsync(productService: true, Configured);

        using var response = await service.Client().GetAsync(Path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await Json(response);
        var data = document.RootElement.GetProperty("data");
        Assert.Equal("config", data.GetProperty("type").GetString());
        Assert.False(data.TryGetProperty("id", out _));

        var attributes = data.GetProperty("attributes");
        Assert.False(string.IsNullOrEmpty(attributes.GetProperty("version").GetString()));

        var environment = attributes.GetProperty("environment");
        Assert.Equal("US", environment.GetProperty("cloudRegion").GetString());
        Assert.Equal("http://web.localhost:8888", environment.GetProperty("vault").GetString());
        Assert.Equal("https://rules.example/fill-assist.json", environment.GetProperty("fillAssistRules").GetString());

        var settings = attributes.GetProperty("settings");
        Assert.True(settings.GetProperty("disableUserRegistration").GetBoolean());
        Assert.False(settings.GetProperty("suppressOnboardingInterstitials").GetBoolean());
    }

    // Typed as they are configured, and only the known ones: a value with no known key is not
    // published, and a known key with no value has nothing to say.
    [Fact]
    public async Task GetConfig_NoSdkKey_ServesKnownFlagsFromFlagValues()
    {
        await using var service = await SessionHost.StartAsync(productService: true, Configured);

        using var response = await service.Client().GetAsync(Path, TestContext.Current.CancellationToken);

        using var document = await Json(response);
        var flags = document.RootElement.GetProperty("data").GetProperty("attributes").GetProperty("featureFlags");
        Assert.True(flags.GetProperty("bool-flag").GetBoolean());
        Assert.Equal(7, flags.GetProperty("int-flag").GetInt32());
        Assert.Equal("teal", flags.GetProperty("string-flag").GetString());
        Assert.False(flags.TryGetProperty("unknown-flag", out _));
        Assert.False(flags.TryGetProperty("known-without-a-value", out _));
    }

    // Nothing configured is still a valid answer: empty environment, settings off, no flags.
    [Fact]
    public async Task GetConfig_NothingConfigured_ReturnsDefaults()
    {
        await using var service = await SessionHost.StartAsync(productService: true);

        using var response = await service.Client().GetAsync(Path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await Json(response);
        var attributes = document.RootElement.GetProperty("data").GetProperty("attributes");
        Assert.Empty(attributes.GetProperty("environment").EnumerateObject());
        Assert.False(attributes.GetProperty("settings").GetProperty("disableUserRegistration").GetBoolean());
        Assert.False(attributes.GetProperty("settings").GetProperty("selfHosted").GetBoolean());
        Assert.Empty(attributes.GetProperty("featureFlags").EnumerateObject());
    }

    // A self-hosted install says so, so a client can tell which kind of install it reached.
    [Fact]
    public async Task GetConfig_SelfHosted_SaysSo()
    {
        await using var service = await SessionHost.StartAsync(productService: true,
            new Dictionary<string, string?> { ["globalSettings:selfHosted"] = "true" });

        using var response = await service.Client().GetAsync(Path, TestContext.Current.CancellationToken);

        using var document = await Json(response);
        Assert.True(document.RootElement.GetProperty("data").GetProperty("attributes").GetProperty("settings")
            .GetProperty("selfHosted").GetBoolean());
    }

    // The install's globalSettings:enableEmailVerification, under the name the server reads too; off when it isn't
    // set.
    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public async Task GetConfig_EmailVerification_TheInstallsSetting(string? setting, bool expected)
    {
        await using var service = await SessionHost.StartAsync(productService: true,
            new Dictionary<string, string?> { ["globalSettings:enableEmailVerification"] = setting });

        using var response = await service.Client().GetAsync(Path, TestContext.Current.CancellationToken);

        using var document = await Json(response);
        Assert.Equal(expected, document.RootElement.GetProperty("data").GetProperty("attributes").GetProperty("settings")
            .GetProperty("enableEmailVerification").GetBoolean());
    }

    // The install's globalSettings:enableOpenInviteLinkEmailVerification, under the name the server reads too;
    // on when it isn't set.
    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, true)]
    public async Task GetConfig_OpenInviteLinkEmailVerification_TheInstallsSetting(string? setting, bool expected)
    {
        await using var service = await SessionHost.StartAsync(productService: true,
            new Dictionary<string, string?> { ["globalSettings:enableOpenInviteLinkEmailVerification"] = setting });

        using var response = await service.Client().GetAsync(Path, TestContext.Current.CancellationToken);

        using var document = await Json(response);
        Assert.Equal(expected, document.RootElement.GetProperty("data").GetProperty("attributes").GetProperty("settings")
            .GetProperty("enableOpenInviteLinkEmailVerification").GetBoolean());
    }

    [Fact]
    public async Task GetConfig_Anonymous_EvaluatesForTheAnonymousUser()
    {
        var spy = new SpyContextBuilder();
        await using var service = await StartWithSpy(spy);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Add("Device-Identifier", "device-1");
        request.Headers.Add("Device-Type", "9");
        request.Headers.Add("Bitwarden-Client-Version", "2026.9.1");

        using var response = await service.Client().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var built = Assert.Single(spy.Built);
        Assert.True(built.Multiple);
        Assert.True(built.TryGetContextByKind(LaunchDarkly.Sdk.ContextKind.Default, out var user));
        Assert.Equal(ServiceContextBuilder.AnonymousKey, user.Key);
        Assert.True(user.Anonymous);
        Assert.True(built.TryGetContextByKind(LaunchDarkly.Sdk.ContextKind.Of("device"), out var device));
        Assert.Equal("device-1", device.Key);
    }

    [Fact]
    public async Task GetConfig_SessionToken_EvaluatesForThePersonAndTheirDevice()
    {
        var spy = new SpyContextBuilder();
        await using var service = await StartWithSpy(spy);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            SessionHost.Token(Person, new Dictionary<string, object> { ["device"] = "session-device" }, SessionHost.Scope));
        request.Headers.Add("Device-Identifier", "header-device");

        using var response = await service.Client().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var built = Assert.Single(spy.Built);
        Assert.True(built.TryGetContextByKind(LaunchDarkly.Sdk.ContextKind.Default, out var user));
        Assert.Equal(Person.ToString(), user.Key);
        Assert.False(user.Anonymous);

        // The token's device first, then the request's header.
        Assert.True(built.TryGetContextByKind(LaunchDarkly.Sdk.ContextKind.Of("device"), out var device));
        Assert.Equal("session-device", device.Key);
    }

    // The scope belongs to the API, not to a document anyone may read: a token without it still
    // targets the person rather than being refused.
    [Fact]
    public async Task GetConfig_SessionTokenWithoutTheReadScope_StillAnswered()
    {
        await using var service = await SessionHost.StartAsync(productService: true, Configured);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SessionHost.Token(Person, "something.else"));

        using var response = await service.Client().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // The refusal applies here as everywhere on a product service.
    [Fact]
    public async Task GetConfig_AssertedUserHeader_Refused400()
    {
        await using var service = await SessionHost.StartAsync(productService: true, Configured);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Add(BitwardenHeaders.User, Person.ToString());

        using var response = await service.Client().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = await Json(response);
        Assert.Equal(
            $"The '{BitwardenHeaders.User}' header is not accepted by this service. It is a product service, called by "
            + "people, so whom a request concerns is what the session token names.",
            document.RootElement.GetProperty("errors")[0].GetProperty("detail").GetString());
    }

    [Fact]
    public async Task GetConfig_DomainService_NotFound()
    {
        await using var service = await SessionHost.StartAsync(productService: false, Configured);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SessionHost.Token(null, SessionHost.Scope));

        using var response = await service.Client().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var document = await Json(response);
        Assert.Equal(ErrorDetails.NoSuchRoute, document.RootElement.GetProperty("errors")[0].GetProperty("detail").GetString());
    }

    [Fact]
    public async Task OpenApi_ProductService_PublishesTheAnonymousConfigRead()
    {
        await using var service = await SessionHost.StartAsync(productService: true);

        using var document = await OpenApi(service);

        var operation = document.RootElement.GetProperty("paths").GetProperty(Path).GetProperty("get");
        Assert.Equal("Config", operation.GetProperty("tags")[0].GetString());

        // Anonymous: no security requirement, or an empty one, which says the same.
        if (operation.TryGetProperty("security", out var security))
        {
            Assert.All(security.EnumerateArray(), requirement => Assert.Empty(requirement.EnumerateObject()));
        }

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.TryGetProperty("ConfigDocument", out _));
        var attributes = schemas.GetProperty("Config").GetProperty("properties").GetProperty("attributes");
        var properties = Resolve(schemas, attributes).GetProperty("properties");
        foreach (var name in (string[])["version", "environment", "settings", "featureFlags"])
        {
            Assert.True(properties.TryGetProperty(name, out _), $"attributes.{name} is not published.");
        }

        // A map, so a generated client has somewhere to put the flags.
        Assert.True(properties.GetProperty("featureFlags").TryGetProperty("additionalProperties", out _));
    }

    [Fact]
    public async Task OpenApi_DomainService_DoesNotPublishConfig()
    {
        await using var service = await SessionHost.StartAsync(productService: false);

        using var document = await OpenApi(service);

        Assert.False(document.RootElement.GetProperty("paths").TryGetProperty(Path, out _));
    }

    // The environment's version first.
    [Fact]
    public void GetConfig_TheEnvironmentsVersion_IsTheVersion()
    {
        var config = ConfigEndpoints.GetConfig(new NoFlags(), new Install("2026.10.0"), new Application("No.Such.Assembly"), Empty()).Data;

        Assert.Equal("2026.10.0", config.Version);
    }

    // Without one, the service assembly's informational version, without its build metadata.
    [Fact]
    public void GetConfig_NoEnvironmentVersion_TheServiceAssemblysVersion()
    {
        var assembly = typeof(ConfigEndpointsTests).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        var config = ConfigEndpoints.GetConfig(new NoFlags(), new Install(""), new Application(assembly.GetName().Name!), Empty()).Data;

        Assert.Equal(informational.Split('+')[0], config.Version);
        Assert.DoesNotContain('+', config.Version!);
    }

    // A service whose assembly can't be found has no version to report, and still answers.
    [Fact]
    public void GetConfig_NoVersionAnywhere_NoVersion()
    {
        var config = ConfigEndpoints.GetConfig(new NoFlags(), new Install(""), new Application("No.Such.Assembly"), Empty()).Data;

        Assert.Null(config.Version);
    }

    // An empty value is no value, and a switch reads true only from "true".
    [Fact]
    public void GetConfig_EmptyValuesAndUnreadableSwitches_AreAbsentAndOff()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Service:Environment:CloudRegion"] = "",
                ["Service:Settings:DisableUserRegistration"] = "yes",
                ["Service:Settings:SuppressOnboardingInterstitials"] = "True",
            })
            .Build();

        var config = ConfigEndpoints.GetConfig(new NoFlags(), new Install("1.0.0"), new Application("No.Such.Assembly"), configuration).Data;

        Assert.Null(config.Environment.CloudRegion);
        Assert.False(config.Settings.DisableUserRegistration);
        Assert.True(config.Settings.SuppressOnboardingInterstitials);
    }

    private static IConfiguration Empty() =>
        new ConfigurationBuilder().Build();

    private sealed class NoFlags : IFeatureService
    {
        public bool IsEnabled(string key, bool defaultValue = false) => defaultValue;

        public int GetIntVariation(string key, int defaultValue = 0) => defaultValue;

        public string? GetStringVariation(string key, string? defaultValue = null) => defaultValue;

        public IReadOnlyDictionary<string, JsonValue> GetAll() =>
            new Dictionary<string, JsonValue>();
    }

    private sealed class Install(string version) : IBitwardenEnvironment
    {
        public string Version => version;

        public string? GitHash => null;

        public bool SelfHosted => false;

        public string? SelfHostFlavor => null;
    }

    private sealed class Application(string applicationName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";

        public string ApplicationName { get; set; } = applicationName;

        public string ContentRootPath { get; set; } = "/";

        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static Task<SessionHost> StartWithSpy(SpyContextBuilder spy) =>
        SessionHost.StartAsync(
            productService: true,
            Configured,
            services => services.AddSingleton<IContextBuilder>(provider =>
            {
                spy.Inner = new ServiceContextBuilder(
                    provider.GetRequiredService<IHttpContextAccessor>(),
                    provider.GetRequiredService<IContext>());
                return spy;
            }));

    private static JsonElement Resolve(JsonElement schemas, JsonElement schema) =>
        schema.TryGetProperty("$ref", out var reference)
            ? schemas.GetProperty(reference.GetString()!.Split('/')[^1])
            : schema;

    private static async Task<JsonDocument> OpenApi(SessionHost service)
    {
        using var response = await service.Client().GetAsync("/api/openapi.json", TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return await Json(response);
    }

    private static async Task<JsonDocument> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

    /// <summary>
    /// The platform's own builder, recording what it builds, so a test observes the real
    /// mapping rather than a stand-in for it.
    /// </summary>
    private sealed class SpyContextBuilder : IContextBuilder
    {
        public ServiceContextBuilder? Inner { get; set; }

        public ConcurrentQueue<LdContext> Built { get; } = new();

        public LdContext Build()
        {
            var context = Inner!.Build();
            Built.Enqueue(context);
            return context;
        }
    }
}
