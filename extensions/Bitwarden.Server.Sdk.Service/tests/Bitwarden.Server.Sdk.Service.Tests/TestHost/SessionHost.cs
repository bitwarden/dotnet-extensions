using System.Text;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

// Two service types differ only in ProductServiceAttribute, because an attribute can't be switched at run time.
public sealed class SessionHost : IAsyncDisposable
{
    public const string Scope = "probes.read";

    public const string WriteScope = "probes.write";

    public const string OrganizationCredentialScope = "probes.organization";

    public const string SendScope = "probes.send";

    public const string OtherScope = "probes.other";

    public const string ServiceName = "session-test-service";

    public const string Downstream = "downstream-service";

    public const string ServiceToken = "service-token-issued-to-the-service";

    public const string IssuedContextToken = "context-token-issued-to-the-service";

    public const string Issuer = "https://identity.session.test";

    // Set to take the issuer and keys from a discovery document, as a deployed service does.
    public const string BearerAuthority = "Authentication:Schemes:Bearer:Authority";

    private static readonly SymmetricSecurityKey Key =
        new(Encoding.UTF8.GetBytes("session-host-test-signing-key-signs-nothing-real"));

    private readonly WebApplication _app;

    private SessionHost(WebApplication app, Recorder recorder, ProbeStanding standing)
    {
        _app = app;
        Recorded = recorder;
        Standing = standing;
    }

    public ProbeStanding Standing { get; }

    public Recorder Recorded { get; }

    public HttpClient Client() => _app.GetTestClient();

    public HttpMessageHandler Handler() => _app.GetTestServer().CreateHandler();

    public IServiceIdentity Identity => _app.Services.GetRequiredService<IServiceIdentity>();

    public T Resolve<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    public static async Task<SessionHost> StartAsync(
        bool productService,
        IReadOnlyDictionary<string, string?>? configuration = null,
        Action<IServiceCollection>? services = null,
        Action<Microsoft.AspNetCore.Routing.IEndpointRouteBuilder>? endpoints = null)
    {
        var recorder = new Recorder();
        var standing = new ProbeStanding();
        var settings = configuration ?? new Dictionary<string, string?>();
        ProbeService service = productService
            ? new ProductProbeService(recorder, settings, services, endpoints, standing)
            : new DomainProbeService(recorder, settings, services, endpoints);
        var app = service.Build();
        await app.StartAsync(TestContext.Current.CancellationToken);

        return new SessionHost(app, recorder, standing);
    }

    public static async Task<SessionHost> StartDerivedFromProductServiceAsync()
    {
        var recorder = new Recorder();
        var standing = new ProbeStanding();
        var app = new DerivedProductProbeService(recorder, new Dictionary<string, string?>(), standing).Build();
        await app.StartAsync(TestContext.Current.CancellationToken);

        return new SessionHost(app, recorder, standing);
    }

    public static string Token(Guid? user, params string[] scopes) =>
        Token(user, new Dictionary<string, object>(), scopes);

    // Either kind of host accepts this, so a test about something else isn't also a test about the audience.
    public static readonly string[] EitherAudience = [ServiceName];

    public static string Token(Guid? user, IReadOnlyDictionary<string, object> extra, params string[] scopes) =>
        AddressedToken(EitherAudience, user, extra, scopes);

    public static string AddressedToken(
        IReadOnlyCollection<string> audiences,
        Guid? user,
        IReadOnlyDictionary<string, object> extra,
        params string[] scopes)
    {
        var claims = new Dictionary<string, object>(extra) { ["scope"] = scopes };

        // A test presenting another client's token, such as an organization's API key, names it itself.
        claims.TryAdd("client_id", user is null ? "internal.some-service" : "web");

        if (audiences.Count > 0)
        {
            claims["aud"] = audiences.ToArray();
        }

        if (user is not null)
        {
            claims["sub"] = user.Value.ToString();
        }

        var now = DateTime.UtcNow;

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(5),
            TokenType = "at+jwt",
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
            Claims = claims,
        });
    }

    public static string SignedContext(
        string client = "internal.some-service",
        Guid? organization = null,
        Guid? user = null,
        Guid? provider = null,
        string context = """{"v":1}""",
        string audience = ServiceName,
        string type = ContextToken.Type,
        TimeSpan? lifetime = null,
        string mode = ContextToken.Delegated,
        int hops = 1,
        IReadOnlyDictionary<string, object?>? claims = null,
        string issuer = Issuer,
        bool expires = true,
        SecurityKey? key = null)
    {
        object actor = new Dictionary<string, object> { ["sub"] = "internal.first-service" };
        for (var hop = 1; hop < hops; hop++)
        {
            actor = new Dictionary<string, object> { ["sub"] = $"internal.service-{hop}", [ContextToken.ActorClaim] = actor };
        }

        var payload = new Dictionary<string, object>
        {
            [ContextToken.ClientClaim] = client,
            [ContextToken.ModeClaim] = mode,
            [ContextToken.ActorClaim] = actor,
            [ContextToken.ContextClaim] = context,
        };

        if (organization is not null)
        {
            payload[ContextToken.OrganizationClaim] = organization.Value.ToString();
        }

        if (user is not null)
        {
            payload[ContextToken.UserClaim] = user.Value.ToString();
        }

        if (provider is not null)
        {
            payload[ContextToken.ProviderClaim] = provider.Value.ToString();
        }

        foreach (var (name, value) in claims ?? new Dictionary<string, object?>())
        {
            if (value is null)
            {
                payload.Remove(name);
            }
            else
            {
                payload[name] = value;
            }
        }

        var expiry = DateTime.UtcNow.Add(lifetime ?? TimeSpan.FromMinutes(5));

        // Without exp the handler would add one of its own unless told not to.
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = expires }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = expiry.AddMinutes(-10),
            NotBefore = expiry.AddMinutes(-10),
            Expires = expires ? expiry : null,
            TokenType = type,
            SigningCredentials = new SigningCredentials(key ?? Key, SecurityAlgorithms.HmacSha256),
            Claims = payload,
        });
    }

    public const string Asserted = "Test-Asserted";

    public const string Unsigned = "Test-Unsigned";

    private sealed class ContextSigner(bool domainService) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            if (domainService)
            {
                app.Use((http, following) =>
                {
                    var headers = http.Request.Headers;

                    if (!headers.ContainsKey(BitwardenHeaders.Delegation)
                        && !headers.ContainsKey(Unsigned)
                        && headers.Authorization.FirstOrDefault() is { } bearer
                        && bearer.StartsWith("Bearer ", StringComparison.Ordinal)
                        && Client(bearer["Bearer ".Length..]) is { } client
                        && client.StartsWith(InternalCaller.ClientPrefix, StringComparison.Ordinal))
                    {
                        headers[BitwardenHeaders.Delegation] = SignedContext(
                            client,
                            Owner(headers, BitwardenHeaders.Organization),
                            Owner(headers, BitwardenHeaders.User),
                            Owner(headers, BitwardenHeaders.Provider),
                            headers[BitwardenHeaders.Context].Count == 1 ? headers[BitwardenHeaders.Context][0]! : """{"v":1}""",
                            mode: headers.ContainsKey(Asserted) ? ContextToken.Asserted : ContextToken.Delegated);
                    }

                    return following(http);
                });
            }

            next(app);
        };

        private static string? Client(string token)
        {
            try
            {
                return new JsonWebToken(token).TryGetPayloadValue<string>("client_id", out var client) ? client : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static Guid? Owner(Microsoft.AspNetCore.Http.IHeaderDictionary headers, string name) =>
            headers[name].Count == 1 && Guid.TryParse(headers[name][0], out var owner) && owner != Guid.Empty ? owner : null;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
    }

    [ProductService]
    private class ProductProbeService(
        Recorder recorder,
        IReadOnlyDictionary<string, string?> configuration,
        Action<IServiceCollection>? services = null,
        Action<Microsoft.AspNetCore.Routing.IEndpointRouteBuilder>? endpoints = null,
        ProbeStanding? standing = null)
        : ProbeService(recorder, configuration, services, endpoints, standing);

    // Deliberately unmarked: it is a product service only through its base.
    private sealed class DerivedProductProbeService(Recorder recorder, IReadOnlyDictionary<string, string?> configuration, ProbeStanding standing)
        : ProductProbeService(recorder, configuration, standing: standing);

    private sealed class DomainProbeService(
        Recorder recorder,
        IReadOnlyDictionary<string, string?> configuration,
        Action<IServiceCollection>? services,
        Action<Microsoft.AspNetCore.Routing.IEndpointRouteBuilder>? endpoints)
        : ProbeService(recorder, configuration, services, endpoints);

    private abstract class ProbeService(
        Recorder recorder,
        IReadOnlyDictionary<string, string?> configuration,
        Action<IServiceCollection>? extra,
        Action<Microsoft.AspNetCore.Routing.IEndpointRouteBuilder>? extraEndpoints = null,
        ProbeStanding? standing = null)
        : Service(ServiceName, "Session Test Service", [])
    {
        protected override AuthorizationDefaults Authorization => new()
        {
            Organization = ContextRequirement.Optional,
            ReadScope = Scope,
            WriteScope = WriteScope,
        };

        protected override WebApplicationBuilder CreateBuilder()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Testing",
                ApplicationName = typeof(ProbeService).Assembly.GetName().Name,
            });

            builder.WebHost.UseTestServer();

            // Addresses that resolve nowhere, so a call escaping the recorder fails loudly.
            builder.Configuration[$"Services:{Downstream}:BaseAddress"] = "http://downstream.invalid";
            builder.Configuration[$"Services:{Downstream}:IdentityUri"] = "http://identity.invalid";
            builder.Configuration[$"Services:{Downstream}:CallerSecret"] = "not-a-secret";

            foreach (var (key, value) in configuration)
            {
                builder.Configuration[key] = value;
            }

            return builder;
        }

        protected override void ConfigureServices(IServiceCollection services)
        {
            services.AddSingleton(recorder);
            services.AddSingleton<IdempotencyProbeCounter>();

            services.ConfigureHttpClientDefaults(client =>
                client.ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(recorder)));

            services.AddBitwardenClient<DownstreamClient, DownstreamClient>(Downstream, ["downstream.read"]);

            // The real handler, pointed at a key this process holds (as the platform's own test
            // factory does), so validation is everything a deployed service applies.
            var discovered = configuration.ContainsKey(BearerAuthority);

            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                if (discovered)
                {
                    // The scheme as configuration bound it (no issuer named, so ValidIssuers is an empty
                    // list), with the discovery document Identity would publish: its issuer and key.
                    options.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                    options.Configuration.SigningKeys.Add(Key);
                    return;
                }

                options.Authority = null;
                options.MetadataAddress = null!;
                options.RequireHttpsMetadata = false;
                options.Configuration = new OpenIdConnectConfiguration();
                options.TokenValidationParameters.ValidIssuer = Issuer;
                options.TokenValidationParameters.IssuerSigningKey = Key;
                options.TokenValidationParameters.ValidateIssuer = true;
                options.TokenValidationParameters.ValidateIssuerSigningKey = true;
                options.TokenValidationParameters.ValidateLifetime = true;
            });

            // A domain service believes a call only as its context token says: the headers a test
            // sends from a service are signed, as Identity's exchange would sign them.
            services.AddSingleton<IStartupFilter>(new ContextSigner(this is not ProductProbeService));

            if (standing is not null)
            {
                services.AddSingleton<ICurrentStanding>(standing);
            }

            extra?.Invoke(services);
        }

        protected override void MapEndpoints(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints)
        {
            Probes.Map(endpoints);
            Parity.Map(endpoints);
            ParityRaw.Map(endpoints);
            InstallProbesEndpoints.Map(endpoints);
            DatedProbesEndpoints.Map(endpoints);
            IdempotencyProbes.Map(endpoints);
            extraEndpoints?.Invoke(endpoints);
        }
    }
}

public sealed record NamedOrganization : INamesOrganization
{
    public required Guid OrganizationId { get; init; }
}

public sealed record NamedProvider : INamesProvider
{
    public required Guid ProviderId { get; init; }
}
