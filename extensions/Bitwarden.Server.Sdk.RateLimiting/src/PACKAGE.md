# Bitwarden.Server.Sdk.RateLimiting

**Audience:** engineers configuring the request limits of a Bitwarden service, composing a service host without
Bitwarden.Server.Sdk.Service, or counting limits of their own.

## About

Per-address request limits for Bitwarden services, from rules in the `IpRateLimitOptions` settings Bitwarden's servers
already use, counted in the process or in a Redis every instance of a service shares. Bitwarden.Server.Sdk.Service
registers and orders it for every service; reference it directly only to compose a host yourself, or to count limits of
your own. It depends on ASP.NET Core, Bitwarden.Server.Sdk.Context, Bitwarden.Server.Sdk.CryptoPrimitives, Bitwarden.Server.Sdk.Environment,
Bitwarden.Server.Sdk.Errors, Bitwarden.Server.Sdk.Resources.Caching.Abstractions and StackExchange.Redis.

## Installing

```bash
dotnet add package Bitwarden.Server.Sdk.RateLimiting
```

## Configuration

| Setting                                                              | Default | What it does                                                                                                                                                                                                                                                                                                                                      |
| -------------------------------------------------------------------- | ------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `IpRateLimitOptions:Enabled`                                         | `true`  | Whether limits apply. Off when `IBitwardenEnvironment.SelfHosted` is true, and with no rules, whatever this says.                                                                                                                                                                                                                                 |
| `IpRateLimitOptions:GeneralRules`                                    | None    | The rules: `Endpoint` (default `*`), `Period` (default `1m`), `Limit` (default `0`, refusing every request), `Grants`.                                                                                                                                                                                                                            |
| `IpRateLimitOptions:EnableEndpointRateLimiting`                      | `true`  | Counts each method and path apart. When false, only `*` rules apply, counting all of an address's requests.                                                                                                                                                                                                                                       |
| `IpRateLimitOptions:IpWhitelist`                                     | None    | Addresses and CIDR networks never limited.                                                                                                                                                                                                                                                                                                        |
| `IpRateLimitOptions:EndpointWhitelist`                               | None    | `verb:path` patterns never limited.                                                                                                                                                                                                                                                                                                               |
| `IpRateLimitOptions:HttpStatusCode`                                  | `429`   | The status a request over a limit is refused with.                                                                                                                                                                                                                                                                                                |
| `globalSettings:distributedIpRateLimiting:redisConnectionString`     | None    | A Redis where every instance keeps one shared count. Unset, each process counts on its own.                                                                                                                                                                                                                                                       |
| `globalSettings:distributedIpRateLimiting:enabled`                   | `true`  | Whether a configured Redis is used.                                                                                                                                                                                                                                                                                                               |
| `globalSettings:distributedIpRateLimiting:maxRedisTimeoutsThreshold` | `10`    | How many Redis failures within the window set Redis aside, letting requests through unlimited.                                                                                                                                                                                                                                                    |
| `globalSettings:distributedIpRateLimiting:slidingWindowSeconds`      | `120`   | The window, in seconds, those failures are counted in.                                                                                                                                                                                                                                                                                            |
| `RateLimiting:Secret`                                                | None    | The secret shared counts' keys are derived with: base64 of 32 random bytes, the same on every instance of the service. Required outside `Development` whenever a Redis is configured and enabled, even while limits are off; in `Development` it falls back to the public development secret. Never another secret, such as `Idempotency:Secret`. |

## Key concepts

- **Refused first.** A request over a limit is refused before anything else answers it, with `429`, a `Retry-After`
  header and the standard error document.
- **Matching.** `Endpoint` is `*` or `verb:path`, with `*` for any run of characters and `?` for any one. It is
  matched without case, against the path as sent and the path without a trailing slash and with repeated slashes
  collapsed. `EndpointWhitelist` entries match only the normalized path, so write them without a trailing slash. `Period` is a whole number followed by `s`, `m`, `h` or `d` in lower case, at most 365 days.
- **Counting.** Windows are fixed: one opens with a bucket's first request and lasts the period. Of the rules a request
  matches, the lowest limit for each period counts, shortest period first, and counting stops at the first over its
  limit, so a refused request doesn't spend the longer periods' allowances.
- **Grants.** A rule with `Grants` counts a token request only when its form names exactly one `grant_type` and it is
  one of them, so a rule can count sign-ins apart from a token endpoint's other grants. A request naming none, or
  several, counts as it would against a rule without grants.

## Usage

### Limit requests per address

A host that composes the package itself, rather than building on Bitwarden.Server.Sdk.Service, registers it and adds
its middleware where Service does: after CORS, so a refusal carries the headers a browser needs, and before
authentication. In `Program.cs`:

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddIpRateLimiting();

var app = builder.Build();

app.UseIpRateLimiting();

app.MapGet("/api/v1/widgets", () => "widgets");

app.Run();
```

Then add a rule, in `appsettings.json`:

```json
{
    "IpRateLimitOptions": {
        "GeneralRules": [
            { "Endpoint": "get:/api/v1/widgets", "Period": "10s", "Limit": 2 }
        ]
    }
}
```

A third `GET /api/v1/widgets` within ten seconds is refused `429` with `Retry-After: 10` and an error document whose
code is `too-many-requests`.

Nothing a client writes chooses its address.

### Refuse in another shape

A route whose answer shape somebody else fixed, such as an OAuth token endpoint, can refuse in that shape. Register an
`IIpRateLimitRefusal`. It writes the body; the status and `Retry-After` are already set. In
`TokenEndpointRefusal.cs`:

```csharp
using System.Net.Mime;
using Bitwarden.Server.Sdk.RateLimiting;

public sealed class TokenEndpointRefusal : IIpRateLimitRefusal
{
    public Task WriteAsync(HttpContext http, string message)
    {
        http.Response.ContentType = MediaTypeNames.Application.Json;
        return http.Response.WriteAsJsonAsync(new TokenError("slow_down", message), http.RequestAborted);
    }
}

public sealed record TokenError(string error, string error_description);

public static class TokenEndpointRefusalRegistration
{
    // Registered after AddIpRateLimiting(), which only tries to add its own, so this one is used.
    public static IServiceCollection AddTokenEndpointRefusal(this IServiceCollection services) =>
        services.AddSingleton<IIpRateLimitRefusal, TokenEndpointRefusal>();
}
```

`message` is `Slow down! Too many requests. Try again in {period}.` The refusal you register replaces the standard one
for every route.

### Count limits of your own

The package limits per address. To limit per person, per organization or anything else, count in `IRateLimitCounters`,
the same store the address limits use, as in `InvitationAllowance.cs`:

```csharp
using Bitwarden.Server.Sdk.RateLimiting;

public sealed class InvitationAllowance(IRateLimitCounters counters)
{
    public ValueTask<bool> TryTakeAsync(Guid organization, CancellationToken cancellationToken) =>
        counters.TryTakeAsync($"invitations\n{organization}", limit: 100, period: TimeSpan.FromHours(1), cancellationToken);
}
```

`TryTakeAsync` is true while the window's count is within the limit, and a limit below 1 counts as 1. In Redis the
bucket is held only as its keyed digest, and a Redis failure answers true. `IpRateLimitRules` applies the rule choice described
under Key concepts to rules you define.

## Gotchas and constraints

- **Your service network.** List it in `IpWhitelist`: services call each other and fetch their own tokens.
- **Bad settings stop the host.** A `Period` that doesn't parse or is over 365 days, an `IpWhitelist` entry that is
  neither an address nor a CIDR network (an IPv4 address as four decimal numbers and never mapped into IPv6, an IPv6
  address without brackets, port or zone, a network as its first address), or a Redis connection string that doesn't
  parse throws when the middleware is built, so the host doesn't start.
- **Shared counts hold keyed digests of addresses.** Keys are `{service}:ip-rate-limit:{derived key}`, the bucket
  derived with `CacheKey.DeriveCacheKey` and `RateLimiting:Secret`, and expire with their window. Without the secret,
  reading the Redis doesn't reveal an address, though counts and their timing still show: keep the secret and the
  Redis connection string, which usually carries a password, in secrets.
- **A host sharing counts needs the secret.** Outside `Development`, a host with a Redis configured and enabled, even one whose limits are off, and no
  `RateLimiting:Secret`, or the development secret, doesn't start, with a message naming the setting and never a
  value. Changing the secret starts every window afresh.
- **Redis failing lets requests through.** While Redis is disconnected, or when a call to it fails, the request goes on
  unlimited. After `maxRedisTimeoutsThreshold` failures within `slidingWindowSeconds`, Redis is set aside until the
  window closes. An outage never refuses requests, and never limits them either.
- **Self-hosted installs have no limits.** Self-hosting is read from `IBitwardenEnvironment.SelfHosted`, which
  Bitwarden.Server.Sdk.Service sets from `globalSettings:selfHosted`; a host composed without Service configures
  `SelfHostDetails` itself. A self-hosted operator who needs limits puts them in a proxy in front of the service.
- **Behind a proxy, every request comes from the proxy's address** unless the host takes the client's address from a
  trusted proxy first: Bitwarden.Server.Sdk.Authorization's `UseForwardedClientAddress()`, ahead of this.
- **Endpoint limiting lets a client spread its requests.** With `EnableEndpointRateLimiting` the path is part of the
  bucket, so a client choosing paths spreads its requests across buckets; only a `*` rule without it counts all of an
  address's requests together. Each bucket is also a count the store keeps until its window ends, and nothing caps how
  many a client can open under a `*` or `verb:*` rule: in the process that is memory, in Redis one key each. Prefer
  rules that name their paths, and short periods for the ones that don't.

## Types

| Type                                                                                      | Purpose                                                                     |
| ----------------------------------------------------------------------------------------- | --------------------------------------------------------------------------- |
| `IpRateLimitOptions`, `IpRateLimitRule`                                                   | The `IpRateLimitOptions` settings and one rule                              |
| `DistributedIpRateLimitingOptions`                                                        | The `globalSettings:distributedIpRateLimiting` settings                     |
| `RateLimitSecret`                                                                         | Reads `RateLimiting:Secret`, which shared counts' keys are derived with     |
| `IIpRateLimitRefusal`                                                                     | Writes a refusal's body, for a route whose answer shape somebody else fixed |
| `IRateLimitCounters`, `MemoryRateLimitCounters`                                           | Where counts are kept, for limits of your own too                           |
| `IpRateLimitRules`, `IpRateLimitCount`                                                    | Which rules count a request, in which order and bucket                      |
| `IpRateLimitingServiceCollectionExtensions`, `IpRateLimitingApplicationBuilderExtensions` | `AddIpRateLimiting()` and `UseIpRateLimiting()`                             |
