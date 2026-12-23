using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.CryptoPrimitives;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Idempotency;

/// <summary>
/// Does a write another service sends with an <c>Idempotency-Key</c> at most once, replaying its first completed
/// answer to a repeat (IETF draft "The Idempotency-Key HTTP Header Field").
/// </summary>
/// <remarks>
/// <para>
/// Applies to a write (any method but <c>GET</c>, <c>HEAD</c>, <c>OPTIONS</c> and <c>TRACE</c>) to a mapped operation
/// declaring <see cref="AcceptsIdempotencyKeyAttribute"/> and not asked only to be checked (<c>validateOnly=true</c>),
/// from another service's credential (<see cref="InternalCaller"/>), carrying the header. Everything else passes
/// untouched: an operation that doesn't declare it, and a browser's write, and so every client-facing operation, run
/// every time they arrive, whatever headers they carry.
/// </para>
/// <para>
/// A record is kept per caller (its <c>client_id</c>), key, and the owners its context names. The first request with a key holds it while it runs
/// (<see cref="IdempotencyOptions.Lease"/>); its answer, if it completed (any status below <c>500</c>, written by the
/// operation rather than thrown), is kept for <see cref="IdempotencyOptions.Retention"/>. A repeat with the same
/// method, path, query and body is answered with that answer, marked <c>Idempotency-Replayed: true</c>; one with a
/// different request is refused <c>422</c>; one while the first runs, <c>409</c> with <c>Retry-After</c>, which a
/// service client waits for within its deadline. A record this instance can't open is taken as running. A write that failed (a <c>5xx</c>,
/// or an exception, which the platform answers outside this) keeps nothing, so its repeat runs again.
/// </para>
/// <para>
/// What is kept is what the operation already answered the caller: Protected Data or metadata, never plaintext Vault
/// Data, which no service ever holds. It is sealed with the service's data protection keys before it is stored, since
/// the services that call this one may read its prefix of a shared Redis, and opens only under its own storage key.
/// </para>
/// </remarks>
internal sealed class IdempotentWrites(
    RequestDelegate next,
    IIdempotencyStore store,
    IDataProtectionProvider protection,
    IServiceIdentity identity,
    IOptionsMonitor<IdempotencyOptions> options,
    RecordSecret secret,
    ILogger<IdempotentWrites> logger)
{
    /// <summary>
    /// The <c>Retry-After</c> of a refusal while the first request runs.
    /// </summary>
    internal const int RetryAfterSeconds = 1;

    /// <summary>
    /// The query parameter by which a write asks only to be checked.
    /// </summary>
    internal const string ValidateOnlyParameter = "validateOnly";

    // The first parameter of each derivation, so a storage key and a fingerprint never share an input. The version moves
    // if a derivation's parameters ever change.
    private const string StorageKeyPurpose = "bitwarden.idempotency.storage-key.v1";

    private const string FingerprintPurpose = "bitwarden.idempotency.fingerprint.v1";

    /// <summary>
    /// The headers a replay carries beside the body, as the first answer had them.
    /// </summary>
    private static readonly string[] KeptHeaders = ["Content-Type", "Location", "ETag", "Last-Modified"];

    // Not this package's name, and it stays as it is: a record sealed under one purpose can't be opened under another,
    // so changing it would turn every kept answer into a miss.
    private readonly IDataProtector _sealer = protection.CreateProtector("Bitwarden.Server.Sdk.Service.Idempotency.v1");

    public async Task InvokeAsync(HttpContext http)
    {
        var settings = options.CurrentValue;

        if (!settings.Enabled
            || !IsWrite(http.Request.Method)
            || !http.Request.Headers.TryGetValue(IdempotencyKeys.Header, out var values)
            || http.GetEndpoint() is not { } endpoint
            || endpoint.Metadata.GetMetadata<AcceptsIdempotencyKeyAttribute>() is null
            || IsValidateOnly(http.Request)
            || !InternalCaller.Is(http.User))
        {
            await next(http);
            return;
        }

        if (values.Count != 1 || !IdempotencyKeys.IsValid(values[0]))
        {
            throw new BadHttpRequestException(
                $"{IdempotencyKeys.Header} must be one value of 1 to {IdempotencyKeys.MaximumLength} visible ASCII characters.",
                StatusCodes.Status400BadRequest);
        }

        if (await FingerprintAsync(secret.Value, http.Request, settings.MaximumBytes) is not { } fingerprint)
        {
            logger.LogWarning("A write's body is larger than Idempotency:MaximumBytes; it runs without its idempotency key.");
            await next(http);
            return;
        }

        var caller = http.User.FindFirst(InternalCaller.ClientClaim)!.Value;
        var key = StorageKey(
            secret.Value, identity.Name, caller, values[0]!, http.RequestServices?.GetService(typeof(IContext)) as IContext);
        var pending = Seal(key, new Record { Fingerprint = fingerprint, Nonce = Guid.NewGuid().ToString("N") });
        var claim = await store.ClaimAsync(key, pending, settings.Lease);

        if (claim.Outcome == ClaimOutcome.Unavailable)
        {
            await next(http);
            return;
        }

        if (claim.Outcome == ClaimOutcome.Found)
        {
            // A record this instance can't open (a data protection key it lacks, or a record moved from another storage
            // key) is taken as held, never run past: running it could do the write twice.
            if (Open(key, claim.Existing!) is not { } found)
            {
                logger.LogWarning(
                    "A write's idempotency record could not be opened (a data protection key this instance lacks, or a record moved from another storage key); it is refused as still running.");
                await InProgressAsync(http);
                return;
            }

            if (found.Fingerprint != fingerprint)
            {
                throw new InvalidRequestException(
                    $"This {IdempotencyKeys.Header} was used for a different request. A key names one request; send a new key for a new one.");
            }

            if (found.Status is null)
            {
                await InProgressAsync(http);
                return;
            }

            await ReplayAsync(http, found);
            return;
        }

        await RunAndRecordAsync(http, key, pending, fingerprint, settings);
    }

    /// <summary>
    /// The prefix a service's records are kept under: <c>{service}:idempotency:</c>.
    /// </summary>
    /// <remarks>
    /// It starts with <c>{service}:</c>, the prefix a Redis user of the service's own is granted to write, so a store
    /// shared with other services' keys still holds the records under the service's own name.
    /// </remarks>
    /// <param name="service">The service's name. It may not contain <c>:</c>, <c>{</c> or <c>}</c>.</param>
    /// <exception cref="ArgumentException"><paramref name="service"/> is empty, or contains <c>:</c>, <c>{</c> or <c>}</c>.</exception>
    internal static string Prefix(string service)
    {
        // A ':' would let two services' records share a prefix, and a brace would read as a key template's placeholder.
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        if (service.AsSpan().IndexOfAny(':', '{', '}') >= 0)
        {
            throw new ArgumentException("A name in a key may not contain ':', '{' or '}'.", nameof(service));
        }

        return $"{service}:idempotency:";
    }

    /// <summary>
    /// The storage key: the service's own prefix, and a keyed digest of the service, the caller, its key and whom the
    /// call is about.
    /// </summary>
    /// <remarks>
    /// Whom the call is about (the organization, user and provider <paramref name="context"/> names) is part of the
    /// key, so a caller that sends one key for two people's requests runs both, and never answers one person with the
    /// other's answer.
    /// </remarks>
    internal static string StorageKey(
        CacheSecret secret, string service, string caller, string idempotencyKey, IContext? context = null) =>
        Prefix(service)
        + Derive(
            secret,
            StorageKeyPurpose,
            service,
            caller,
            idempotencyKey,
            context?.OrganizationId?.ToString() ?? "",
            context?.UserId?.ToString() ?? "",
            context?.ProviderId?.ToString() ?? "");

    /// <summary>
    /// A keyed digest of the method, the path, the query and the body's SHA-256; or null when the body is past
    /// <paramref name="limit"/>. Leaves the body where the operation will read it from.
    /// </summary>
    internal static async Task<string?> FingerprintAsync(CacheSecret secret, HttpRequest request, int limit)
    {
        using var bodyDigest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        request.EnableBuffering();
        var buffer = new byte[16 * 1024];
        long read = 0;

        try
        {
            int count;
            while ((count = await request.Body.ReadAsync(buffer)) > 0)
            {
                read += count;
                if (read > limit)
                {
                    return null;
                }

                bodyDigest.AppendData(buffer, 0, count);
            }
        }
        finally
        {
            request.Body.Position = 0;
        }

        return Derive(
            secret,
            FingerprintPurpose,
            request.Method,
            request.Path.Value ?? "",
            request.QueryString.Value ?? "",
            Convert.ToHexStringLower(bodyDigest.GetHashAndReset()));
    }

    /// <summary>
    /// Whether the request asks only to be checked (<c>validateOnly=true</c>): it changes nothing, so it is answered
    /// afresh every time rather than from a record, which could be older than the state it checks.
    /// </summary>
    internal static bool IsValidateOnly(HttpRequest request) =>
        request.Query.TryGetValue(ValidateOnlyParameter, out var values)
        && values.Count == 1
        && bool.TryParse(values[0], out var validateOnly)
        && validateOnly;

    private static string Derive(CacheSecret secret, params ReadOnlySpan<string> parameters) =>
        Convert.ToHexStringLower(CacheKey.DeriveCacheKey(secret, parameters).AsSpan());

    private async Task RunAndRecordAsync(HttpContext http, string key, string pending, string fingerprint, IdempotencyOptions settings)
    {
        var original = http.Response.Body;
        using var capture = new CapturingStream(original, settings.MaximumBytes);
        http.Response.Body = capture;

        // A caller that leaves sends the write again, and an answer cut short by its leaving would be replayed to it.
        var aborted = http.RequestAborted;
        http.RequestAborted = CancellationToken.None;

        try
        {
            await next(http);
        }
        catch
        {
            await store.ReleaseAsync(key, pending);
            throw;
        }
        finally
        {
            http.Response.Body = original;
            http.RequestAborted = aborted;
        }

        if (http.Response.StatusCode >= StatusCodes.Status500InternalServerError || capture.Overflowed)
        {
            if (capture.Overflowed)
            {
                logger.LogWarning("A write's answer is larger than Idempotency:MaximumBytes; it is not kept, so a repeat runs again.");
            }

            await store.ReleaseAsync(key, pending);
            return;
        }

        var answer = new Record
        {
            Fingerprint = fingerprint,
            Status = http.Response.StatusCode,
            Headers = KeptHeaders
                .Where(name => http.Response.Headers.ContainsKey(name))
                .ToDictionary(name => name, name => http.Response.Headers[name].ToString(), StringComparer.OrdinalIgnoreCase),
            Body = capture.Captured,
        };

        await store.CompleteAsync(key, pending, Seal(key, answer), settings.Retention);
    }

    /// <summary>
    /// <c>409</c>, with <c>Retry-After</c>: the first request with this key is still running. Written here rather than
    /// thrown, since the exception handler would clear the header; a service client waits and tries again within its
    /// deadline, and gets the replayed answer once the first has finished.
    /// </summary>
    private static Task InProgressAsync(HttpContext http)
    {
        http.Response.StatusCode = StatusCodes.Status409Conflict;
        http.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        http.Response.ContentType = System.Net.Mime.MediaTypeNames.Application.Json;

        return http.Response.WriteAsJsonAsync(
            new Bitwarden.Server.Sdk.Errors.ErrorResponse
            {
                Errors =
                [
                    new Bitwarden.Server.Sdk.Errors.Error
                    {
                        Status = "409",
                        Code = Bitwarden.Server.Sdk.Errors.ErrorCodes.Conflict,
                        Title = Bitwarden.Server.Sdk.Errors.ErrorTitles.Conflict,
                        Detail = $"A request with this {IdempotencyKeys.Header} is still being processed. Try again once it has finished.",
                    },
                ],
            });
    }

    private static async Task ReplayAsync(HttpContext http, Record answer)
    {
        http.Response.StatusCode = answer.Status!.Value;

        foreach (var (name, value) in answer.Headers ?? [])
        {
            http.Response.Headers[name] = value;
        }

        http.Response.Headers[IdempotencyKeys.ReplayedHeader] = "true";

        if (answer.Body is { Length: > 0 } body)
        {
            http.Response.ContentLength = body.Length;
            await http.Response.Body.WriteAsync(body);
        }
    }

    private static bool IsWrite(string method) =>
        !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method) && !HttpMethods.IsTrace(method);

    private string Seal(string key, Record record) =>
        _sealer.CreateProtector(key).Protect(JsonSerializer.Serialize(record, IdempotencyJsonContext.Default.Record));

    private Record? Open(string key, string sealedRecord)
    {
        try
        {
            return JsonSerializer.Deserialize(
                _sealer.CreateProtector(key).Unprotect(sealedRecord), IdempotencyJsonContext.Default.Record);
        }
        catch (Exception failure) when (failure is CryptographicException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A key's record: the request's fingerprint, and once it completed, its answer.
    /// </summary>
    internal sealed record Record
    {
        [JsonPropertyName("f")]
        public required string Fingerprint { get; init; }

        /// <summary>
        /// Makes a pending record this request's own, so only it lets go of the key.
        /// </summary>
        [JsonPropertyName("n")]
        public string? Nonce { get; init; }

        [JsonPropertyName("s")]
        public int? Status { get; init; }

        [JsonPropertyName("h")]
        public Dictionary<string, string>? Headers { get; init; }

        [JsonPropertyName("b")]
        public byte[]? Body { get; init; }
    }
}
