# Bitwarden.Server.Sdk.RateLimiting

**Audience:** engineers changing this package.

Per-address request limits for Bitwarden services, counted in the process or in a shared Redis. See
[PACKAGE.md](PACKAGE.md) for how to use it.

## What belongs here

Limits counted per client address, from the `IpRateLimitOptions` and `globalSettings:distributedIpRateLimiting`
settings operators already have, and the counting store a service can reuse for limits of its own. Keep the settings'
shape: renaming or moving one breaks existing configuration. Whether the install is self-hosted comes from
`IBitwardenEnvironment.SelfHosted`, as in the other packages, not from a setting this package reads. Working out the client's address from a proxy belongs to
Bitwarden.Server.Sdk.Authorization, which runs first; this package only reads `HttpContext.Connection.RemoteIpAddress`.

## How it works

```mermaid
sequenceDiagram
    participant Client
    participant Proxy as Trusted proxy
    participant Service as Receiving service instance
    participant Store as Shared counter store (Redis)
    participant Pipeline as Rest of the pipeline

    Client->>Proxy: Request
    Proxy->>Service: Request, with the client's address forwarded
    Note over Service: The address comes from the connection, already<br/>replaced with what the trusted proxy saw
    alt Self-hosted, limits off, no rules, no address, or a whitelisted address or endpoint
        Service->>Pipeline: Request, not counted
    else Counted
        loop Each chosen rule, shortest period first, until one is over
            alt Redis set aside after repeated failures, or disconnected
                Note over Service: Redis isn't called, and the request goes on uncounted
            else
                Service->>Store: Add one to the window's count, setting its expiry when it has none
                alt Redis fails
                    Store-->>Service: Failure
                    Note over Service: The request goes on uncounted
                else Counted
                    Store-->>Service: The window's count
                end
            end
        end
        alt Over a limit
            Service-->>Client: The configured status (429 by default), Retry-After, error document
        else Within every limit
            Service->>Pipeline: Request
        end
    end
```

`IpRateLimiting` reads the settings once and decides what is counted. `IpRateLimitRules` chooses the rules, their order
and their buckets. Without a Redis, the counts are kept in the receiving instance's memory instead.

- **Buckets.** A rule's bucket joins its pattern, period, limit and sorted grants, so two rules differing only in their
  limit or grants never share a window. With endpoint limiting the method and normalized path follow, then the address.
  Redis keys are `{service}:ip-rate-limit:` and the hex of `CacheKey.DeriveCacheKey(secret, "ip-rate-limit", bucket)`,
  where the service is `IServiceIdentity.Name` or else the host's application name, so two services with a rule for
  the same route don't count each other's requests. The secret is `RateLimitSecret`'s own, read where
  the Redis counters are made, so a host missing it fails as the pipeline is built.
- **One Redis step.** A Lua script, which Redis runs as one step, increments the key and sets the window's expiry when
  the key has none, so a window can't be left without one.
- **Normalizing the path.** Routing serves `/connect/token/` and `//connect/token` as `/connect/token`, so rules match
  the normalized path; they also match the path as sent, so normalizing never takes a request out of a rule.
- **Reading the grant.** Only when a matching rule names grants, and only from a form: the body is buffered and rewound
  so the endpoint reads the same form. A form the server won't read names no grant. A repeated `grant_type` names none,
  rather than the joined values.
- **Startup checks.** `IpRateLimiting` is a singleton the middleware takes in its constructor, so the settings it parses
  (periods, whitelist networks, the Redis connection string) fail as the pipeline is built.
- **Not AOT-compatible.** The refusal writes the error document with the host's own JSON options, by reflection, so
  the project sets `IsAotCompatible` to false rather than suppressing the warnings.

A change must keep:

- **Nothing a client writes chooses its address.** `IpRateLimiting.CountAsync` reads only
  `Connection.RemoteIpAddress`.
- **No address in clear in a shared store.**
- **An outage never refuses.** `RedisRateLimitCounters.TryTakeAsync` returns true when Redis fails.

## Testing

Every type with logic has a test class of the same name in `tests/Bitwarden.Server.Sdk.RateLimiting.Tests`. The Redis
counters' tests start a Redis container, so they need Docker.

```bash
dotnet test --project extensions/Bitwarden.Server.Sdk.RateLimiting/tests/Bitwarden.Server.Sdk.RateLimiting.Tests
```
