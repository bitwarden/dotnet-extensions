# Bitwarden.Server.Sdk.CryptoPrimitives

## About

Cryptographic primitives built only on `System.Security.Cryptography`.

## Installing

```bash
dotnet add package Bitwarden.Server.Sdk.CryptoPrimitives
```

## Usage

### Derive a cache key

Derive a 32-byte cache key from a secret and a list of strings:

```csharp
var secret = CacheSecret.FromString(configuration["Caching:Secret"]!);  // base64, 32 bytes
var key = CacheKey.DeriveCacheKey(secret, "account-by-email", email);
var redisKey = key.ToString();  // base64
```

The key is `HMAC-SHA-256(secret, LP(p0) || ... || LP(pn))`, where
`LP(x) = uint64_be(len(utf8(x))) || utf8(x)`. The length prefixes keep `("ab", "c")` and `("a", "bc")`
apart.

Pass bytes, such as a request body, as a `byte[]` or a `ReadOnlyMemory<byte>`, alone or mixed with
strings:

```csharp
var key = CacheKey.DeriveCacheKey(secret, "request-fingerprint", method, path, body);
```

With any bytes parameter, the key is `HMAC-SHA-256(secret, E(p0) || ... || E(pn))`, where
`E(x) = type(x) || uint64_be(len(bytes(x))) || bytes(x)`. `type(x)` is `0x01` for a string, whose bytes
are its UTF-8, and `0x02` for bytes. The type keeps `"ab"` and `[0x61, 0x62]` apart.

`CacheSecret.Development` is 32 zero bytes, the same as `default`. Use it only in development:
anyone can derive the same keys from it.

## Gotchas and constraints

- A parameter that is not valid UTF-16, such as a lone surrogate, throws `EncoderFallbackException`
  rather than being replaced and colliding with another string.
- Changing one parameter from a string to bytes changes the key, even when the bytes are the string's
  UTF-8.
- `FromString` reads base64 for both types. A `CacheKey` writes it with `ToString()`. A `CacheSecret`'s
  `ToString()` returns a fixed marker, never the secret, so logging one gives nothing away; `ToBase64()` writes the
  secret itself, only for storing it where secrets are kept.

## Types

| Type                | Purpose                                         |
| ------------------- | ----------------------------------------------- |
| `CacheSecret`       | The 32-byte secret cache keys are derived from  |
| `CacheKey`          | A 32-byte cache key derived from a secret       |
| `CacheKeyParameter` | A text or bytes input to a cache key            |
