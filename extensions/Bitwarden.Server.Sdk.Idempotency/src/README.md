# Bitwarden.Server.Sdk.Idempotency

**Audience:** engineers changing this package.

The middleware and store that do a keyed write from another Bitwarden service at most once. See
[PACKAGE.md](PACKAGE.md) for how to use it.

## What belongs here

The server side of idempotency keys only: deciding which requests are recorded, the record, and its stores. The header
name, the key's rules and what a client sends live in Bitwarden.Server.Sdk.Idempotency.Abstractions, which a client
references without ASP.NET Core. Publishing the mark in a service's contract lives in Bitwarden.Server.Sdk.Service.

## How it works

- **`IdempotentWrites`** is the middleware. It needs the endpoint chosen and the caller authenticated, which is why
  `UseIdempotencyKeys()` goes last. A refusal earlier in the pipeline is never recorded.
- **The record.** `StorageKey` builds the key; `FingerprintAsync` buffers the body and rewinds it for the operation. Both
  derive with `CacheKey.DeriveCacheKey`, each value its own parameter after a purpose of its own; the fingerprint takes
  the body as its SHA-256.
- **The secret.** `RecordSecret` reads `Idempotency:RecordSecret` as the host starts. Without a Redis, records never
  leave the process, so an unset secret is `CacheSecret.Development`.
- **Claim, then complete or release.** `IIdempotencyStore.ClaimAsync` stores a pending record with a nonce for `Lease`,
  so only the request that holds it releases it. Nothing renews the lease. A completed answer replaces it for
  `Retention`, unless another write has claimed the key since; a `5xx`, an exception or an answer past `MaximumBytes`
  (`CapturingStream.Overflowed`) releases it. `ClaimOutcome.Unavailable`, which the Redis store returns, with a warning,
  while it is not connected and on a `RedisException` or timeout, runs the request without a key.
- **The `409` is written, not thrown,** because the exception handler would clear `Retry-After`.
- **Sealing.** Purpose `Bitwarden.Server.Sdk.Service.Idempotency.v1`, then the record's storage key as a sub-purpose, so
  a record moved to another key can't be opened there. The purpose isn't this package's name, and must stay as it is, or
  every kept answer becomes unopenable.
- **Choosing the store.** `AddIdempotencyKeys` takes `KeyManagementOptions.XmlRepository` as the sign of a persisted key
  ring. `SharedKeyRingCheck` refuses Redis without one as the host starts.

## Testing

Every type with logic has a test class of the same name in `tests/Bitwarden.Server.Sdk.Idempotency.Tests`. The Redis
store's tests start a Redis container, so they need Docker.

```bash
dotnet test --project extensions/Bitwarden.Server.Sdk.Idempotency/tests/Bitwarden.Server.Sdk.Idempotency.Tests
```

The middleware is also tested inside a whole service host, in Bitwarden.Server.Sdk.Service's tests. A change must keep:

- **At most once.** A write never runs twice for one caller and key while its record is kept, even across instances
  and when a record can't be opened.
- **Failures never replayed.** Only an answer below `500`, written by the operation, is kept.
- **Records sealed, under the protector's original purpose and their own storage key.**
- **Between services only.** A browser's write is never recorded.
- **Opt-in.** An operation without `[AcceptsIdempotencyKey]` is never recorded, whatever it carries.
