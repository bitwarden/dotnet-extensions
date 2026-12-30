using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.CryptoPrimitives;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// Holds the access token a service presents when calling another, and replaces it before it
/// expires.
/// </summary>
/// <remarks>
/// <para>
/// One per configured client, so two clients calling different services with different scopes do
/// not share a token, and each token names the one service it is for
/// (<see cref="BitwardenClientOptions.Audience"/>).
/// </para>
/// <para>
/// The first call past the renewal time starts a renewal and, like every call until the new token arrives, is given
/// the held one. A renewal that fails is tried again <see cref="RetryAfter"/> later. A call waits for Identity only
/// when no token is held, or the held one is within <see cref="ExpiryMargin"/> of expiring by the wall clock. Calls
/// that wait for the same token, a context token included, share one request, which none of them cancels by giving up.
/// </para>
/// <para>
/// A failure to obtain a token is raised, not swallowed. Sending the call anyway produces a 401
/// that reads as an authorization problem at the callee, which is the wrong place to start
/// looking for a credential that was never issued.
/// </para>
/// </remarks>
internal sealed class ServiceTokenProvider : IServiceTokenProvider, IDisposable
{
    private readonly IHttpClientFactory _clients;
    private readonly BitwardenClientOptions _options;
    private readonly ILogger<ServiceTokenProvider> _logger;
    private readonly TimeProvider _time;
    private readonly Lock _sync = new();
    private readonly CancellationTokenSource _stopping = new();

    // The token and its times, replaced together so a reader never pairs one token with another's times.
    private volatile HeldToken? _held;

    // These four are read and written under _sync.
    private Task<string>? _renewal;
    private DateTimeOffset _retryAt;
    private bool _disposed;
    private readonly Dictionary<CacheKey, Task<string>> _exchanges = [];

    /// <summary>
    /// Signs this service's client assertions, when it has a <see cref="BitwardenClientOptions.CallerKey"/>.
    /// </summary>
    private readonly ClientAssertion? _assertion;

    /// <summary>
    /// Identity's issuer, read from its discovery document once and kept: an assertion's audience.
    /// </summary>
    private string? _issuer;

    /// <param name="clients">Used to obtain a client for the token endpoint itself.</param>
    /// <param name="options">The credential and where to present it.</param>
    /// <param name="logger">Records renewals and failures.</param>
    /// <param name="time">The wall clock a token's renewal time is kept by; the system's when none is given.</param>
    public ServiceTokenProvider(
        IHttpClientFactory clients,
        BitwardenClientOptions options,
        ILogger<ServiceTokenProvider> logger,
        TimeProvider? time = null)
    {
        _clients = clients;
        _options = options;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _assertion = string.IsNullOrWhiteSpace(options.CallerKey) ? null : ClientAssertion.FromPrivateKey(options.CallerKey);
    }

    /// <summary>
    /// The name of the <see cref="IHttpClientFactory"/> client used for token requests.
    /// </summary>
    public const string TokenClientName = "bitwarden-service-token";

    /// <summary>
    /// How long before it expires a held token stops being used, for a clock that differs from the callee's and the
    /// time the call takes to reach it. At most a tenth of the token's lifetime.
    /// </summary>
    internal static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long after one background renewal starts the next may, when the first failed.
    /// </summary>
    internal static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The wait before a token request is sent again, times 0.5 to 1.5.
    /// </summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// How long one request to the token endpoint may take: the bound on a renewal no call waits for, in place of
    /// .NET's default 100 seconds. A call waiting for a token is bounded too by its client's
    /// <see cref="BitwardenClientOptions.Timeout"/>, whichever passes first; the two are the same by default, so a call
    /// waits for Identity as long as for the callee.
    /// </summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The service named when obtaining a token is what failed (<see cref="ServiceUnavailableException.Service"/>), in
    /// place of the callee, which was never asked.
    /// </summary>
    public const string Issuer = "identity";

    /// <inheritdoc />
    /// <exception cref="ServiceUnavailableException">Identity is unavailable (<see cref="Issuer"/>).</exception>
    /// <exception cref="ServiceCallException">Identity refused this service's credential.</exception>
    public async Task<string> GetAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();

        if (_held is not { } held || now >= held.UsableUntil)
        {
            return await RenewAsync().WaitAsync(cancellationToken);
        }

        if (now >= held.RenewAt)
        {
            RenewInBackground();
        }

        return held.Token;
    }

    /// <summary>
    /// The renewal under way, or a new one.
    /// </summary>
    private Task<string> RenewAsync()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // Another call's renewal may have finished since the caller looked.
            if (_held is { } held && _time.GetUtcNow() < held.RenewAt)
            {
                return Task.FromResult(held.Token);
            }

            return _renewal is { IsCompleted: false } ? _renewal : StartRenewal();
        }
    }

    private void RenewInBackground()
    {
        lock (_sync)
        {
            var now = _time.GetUtcNow();

            if (_disposed || _renewal is { IsCompleted: false } || now < _retryAt || now < _held?.RenewAt)
            {
                return;
            }

            _retryAt = now + RetryAfter;
            _ = ReportFailureAsync(StartRenewal());
        }
    }

    private Task<string> StartRenewal()
    {
        var stopping = _stopping.Token;
        return _renewal = Task.Run(() => AcquireAsync(stopping), CancellationToken.None);
    }

    private async Task ReportFailureAsync(Task<string> renewal)
    {
        try
        {
            await renewal;
        }
        catch (Exception exception)
        {
            if (!_stopping.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Could not renew the token for internal.{Caller}; using the one held.", _options.CallerName);
            }
        }
    }

    private async Task<string> AcquireAsync(CancellationToken cancellationToken)
    {
        var asked = _time.GetUtcNow();
        var fields = new List<KeyValuePair<string, string>>
        {
            new("grant_type", "client_credentials"),
            new("scope", string.Join(' ', _options.Scopes)),
            // The one service this token is for (RFC 8693's parameter, which the authorization
            // server reads for every grant): a token per callee.
            new("audience", _options.Audience),
        };

        var issued = await RequestAsync(
            fields,
            "a token",
            "The credential, the scopes or callees it may request, or the identity address is wrong.",
            cancellationToken);

        var lifetime = TimeSpan.FromSeconds(issued.ExpiresIn);
        var margin = lifetime / 10 < ExpiryMargin ? lifetime / 10 : ExpiryMargin;
        var usableUntil = asked + lifetime - margin;
        var renewAt = asked + Renewal(issued.ExpiresIn);
        _held = new HeldToken(issued.AccessToken, renewAt < usableUntil ? renewAt : usableUntil, usableUntil);

        _logger.LogInformation(
            "Obtained a token for internal.{Caller}, valid for {Seconds}s.",
            _options.CallerName,
            issued.ExpiresIn);

        return issued.AccessToken;
    }

    /// <summary>
    /// Context tokens held, by the subject, callee and context they were issued for, until their
    /// renewal time. Bounded: past <see cref="MaximumContextTokens"/> the expired go, and if that is
    /// not enough, all of them.
    /// </summary>
    private readonly ConcurrentDictionary<CacheKey, (string Token, DateTimeOffset RenewAt)> _contextTokens = new();

    /// <summary>
    /// How many context tokens one client holds at most.
    /// </summary>
    internal const int MaximumContextTokens = 10_000;

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// RFC 8693 token exchange at Identity, as this service (<c>internal.{name}</c>, with its client assertion or its secret),
    /// for the callee this provider serves. The subject is what the caller was handed: a person's
    /// token at a product service, the context token a domain service was called with; or, for a
    /// call that is the service's own, its own service token for the callee. Identity checks the
    /// subject is addressed to this service and agrees with what is asserted, and signs the context
    /// for this callee and this caller alone.
    /// </para>
    /// <para>
    /// Kept until <see cref="BitwardenClientOptions.RefreshAt"/> of its life for the same subject,
    /// callee and context, so a person's requests cost one exchange per callee every few minutes,
    /// not one per call. Keyed by a digest, so no token is held as a key. A failure is raised, as
    /// for the service token: a call sent without one is refused by the callee.
    /// </para>
    /// </remarks>
    /// <exception cref="ServiceUnavailableException">Identity is unavailable (<see cref="Issuer"/>).</exception>
    /// <exception cref="ServiceCallException">Identity refused the exchange.</exception>
    public async Task<string?> GetContextTokenAsync(
        ContextAssertion assertion,
        string? subjectToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(assertion);

        var key = ContextKey(assertion, subjectToken);

        if (_contextTokens.TryGetValue(key, out var held) && _time.GetUtcNow() < held.RenewAt)
        {
            return held.Token;
        }

        return await ExchangeAsync(key, assertion, subjectToken).WaitAsync(cancellationToken);
    }

    /// <summary>
    /// The exchange under way for this context token, or a new one.
    /// </summary>
    private Task<string> ExchangeAsync(CacheKey key, ContextAssertion assertion, string? subjectToken)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // Another call's exchange may have finished since the caller looked.
            if (_contextTokens.TryGetValue(key, out var held) && _time.GetUtcNow() < held.RenewAt)
            {
                return Task.FromResult(held.Token);
            }

            if (!_exchanges.TryGetValue(key, out var exchange))
            {
                var stopping = _stopping.Token;
                exchange = Task.Run(() => AcquireContextTokenAsync(key, assertion, subjectToken, stopping), CancellationToken.None);
                _exchanges.Add(key, exchange);
            }

            return exchange;
        }
    }

    private async Task<string> AcquireContextTokenAsync(
        CacheKey key,
        ContextAssertion assertion,
        string? subjectToken,
        CancellationToken cancellationToken)
    {
        try
        {
            var subject = subjectToken ?? await GetAsync(cancellationToken);
            var fields = new List<KeyValuePair<string, string>>
            {
                new("grant_type", "urn:ietf:params:oauth:grant-type:token-exchange"),
                new("audience", _options.Audience),
                new("requested_token_type", ContextToken.TokenType),
                new("subject_token", subject),
                new("subject_token_type", IsContextToken(subject) ? ContextToken.TokenType : ContextToken.AccessTokenType),
                new(ContextToken.ContextClaim, assertion.Context),
            };

            if (assertion.Organization is { } organization)
            {
                fields.Add(new(ContextToken.OrganizationClaim, organization.ToString()));
            }

            if (assertion.User is { } user)
            {
                fields.Add(new(ContextToken.UserClaim, user.ToString()));
            }

            if (assertion.Provider is { } provider)
            {
                fields.Add(new(ContextToken.ProviderClaim, provider.ToString()));
            }

            var issued = await RequestAsync(
                fields,
                "a context token",
                "The subject or the asserted context was refused, or the credential is wrong.",
                cancellationToken);

            if (_contextTokens.Count >= MaximumContextTokens)
            {
                var now = _time.GetUtcNow();

                foreach (var expired in _contextTokens.Where(entry => entry.Value.RenewAt <= now).Select(entry => entry.Key).ToList())
                {
                    _contextTokens.TryRemove(expired, out _);
                }

                if (_contextTokens.Count >= MaximumContextTokens)
                {
                    _contextTokens.Clear();
                }
            }

            _contextTokens[key] = (issued.AccessToken, _time.GetUtcNow() + Renewal(issued.ExpiresIn));
            return issued.AccessToken;
        }
        finally
        {
            lock (_sync)
            {
                _exchanges.Remove(key);
            }
        }
    }

    /// <summary>
    /// This service's client authentication for one token request: a <see cref="ClientAssertion"/> signed with its
    /// <see cref="BitwardenClientOptions.CallerKey"/> when it has one (RFC 7523's <c>private_key_jwt</c>), addressed to
    /// Identity's issuer; otherwise its secret (<c>client_secret_post</c>). Never both: a request authenticated twice is
    /// refused.
    /// </summary>
    /// <exception cref="ServiceUnavailableException">Identity's issuer couldn't be read.</exception>
    private async Task<IReadOnlyList<KeyValuePair<string, string>>> AuthenticationAsync(CancellationToken cancellationToken)
    {
        var clientId = $"internal.{_options.CallerName}";

        if (_assertion is null)
        {
            return [new("client_id", clientId), new("client_secret", _options.CallerSecret)];
        }

        var issuer = _issuer ??= await IssuerAsync(cancellationToken);

        return
        [
            new("client_id", clientId),
            new("client_assertion_type", ClientAssertion.Type),
            new("client_assertion", _assertion.Create(clientId, issuer, _time.GetUtcNow())),
        ];
    }

    /// <summary>
    /// Identity's issuer, from its discovery document at <see cref="BitwardenClientOptions.IdentityUri"/>: the name it
    /// signs as, which may differ from the address this service reaches it at (its public address, say).
    /// </summary>
    private async Task<string> IssuerAsync(CancellationToken cancellationToken)
    {
        var http = _clients.CreateClient(TokenClientName);

        try
        {
            using var response = await http.GetAsync(
                $"{_options.IdentityUri.TrimEnd('/')}/.well-known/openid-configuration", cancellationToken);
            response.EnsureSuccessStatusCode();

            var document = await response.Content.ReadFromJsonAsync(ServiceClientJsonContext.Default.IssuerDocument, cancellationToken);

            return document?.Issuer is { Length: > 0 } issuer
                ? issuer
                : throw new ServiceUnavailableException(Issuer, "published no issuer in its discovery document");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ServiceUnavailableException(
                Issuer, $"could not be asked for its issuer for calls to {_options.Audience}", exception);
        }
    }

    /// <summary>
    /// Asks Identity's token endpoint for a token, with its failures said as what they are: Identity unavailable, or
    /// this service's own credential refused. Never as the callee's answer, which was never asked for.
    /// </summary>
    /// <param name="fields">The form, without this service's client authentication.</param>
    /// <param name="what">What is asked for, completing "could not obtain …".</param>
    /// <param name="refused">Why Identity might refuse it, for the one who reads the log when its answer doesn't say.</param>
    /// <param name="cancellationToken">The call's own, bounded by its client's deadline.</param>
    /// <exception cref="ServiceUnavailableException">
    /// Identity could not be reached, did not answer within <see cref="RequestTimeout"/>, answered <c>408</c>,
    /// <c>429</c> or any <c>5xx</c>, or answered a success whose body is not JSON.
    /// </exception>
    /// <exception cref="ServiceCallException">
    /// Identity refused, answered anything else unsuccessful, or answered with no access token. Its <see cref="ServiceCallException.Status"/> is
    /// <c>500</c>, this service's own failure, so no caller reads Identity's status as the callee's (a <c>404</c> as
    /// "not found"); Identity's status is in the message and the inner <see cref="HttpRequestException.StatusCode"/>.
    /// </exception>
    private async Task<IssuedToken> RequestAsync(
        IEnumerable<KeyValuePair<string, string>> fields,
        string what,
        string refused,
        CancellationToken cancellationToken)
    {
        var http = _clients.CreateClient(TokenClientName);

        try
        {
            using var response = await SendAsync(http, fields, cancellationToken);

            if (response.StatusCode is >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
            {
                throw new ServiceUnavailableException(
                    Issuer,
                    $"answered {(int)response.StatusCode} when asked for {what} for calls to {_options.Audience}");
            }

            if (!response.IsSuccessStatusCode)
            {
                var reason = await ErrorAsync(response, cancellationToken) is { } error ? $"Its error is '{error}'." : refused;
                var message = $"internal.{_options.CallerName} could not obtain {what} for {_options.Audience} from "
                    + $"{_options.IdentityUri}, which answered {(int)response.StatusCode}. {reason}";

                throw new ServiceCallException(
                    HttpStatusCode.InternalServerError,
                    message,
                    null,
                    new HttpRequestException(message, null, response.StatusCode));
            }

            IssuedToken? issued;

            try
            {
                issued = await response.Content.ReadFromJsonAsync(ServiceClientJsonContext.Default.IssuedToken, cancellationToken);
            }
            catch (JsonException exception)
            {
                // A success whose body is no token at all (a proxy's page, a misrouted address): Identity was not the
                // one that answered.
                throw new ServiceUnavailableException(
                    Issuer,
                    $"answered {(int)response.StatusCode} with no readable token when asked for {what} for calls to {_options.Audience}",
                    exception);
            }

            // A token answer with no access token would send the call with no credential, and the callee's 401 would
            // point at the wrong place.
            return issued is { AccessToken.Length: > 0 }
                ? issued
                : throw new ServiceCallException(
                    HttpStatusCode.InternalServerError,
                    $"The token endpoint returned no access token when asked for {what}.");
        }
        catch (HttpRequestException exception)
        {
            throw new ServiceUnavailableException(
                Issuer,
                $"could not be reached for {what} for calls to {_options.Audience}",
                exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Cancelled, but not by the token passed in (the call's deadline, or the caller giving up): the token
            // client's own bound (RequestTimeout). However the client words it, a timeout inside the response's body
            // included, it is Identity not answering.
            throw new ServiceUnavailableException(
                Issuer,
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"did not issue {what} for calls to {_options.Audience} within {http.Timeout.TotalSeconds:0.###} seconds"),
                exception);
        }
    }

    /// <summary>
    /// Sends a token request, once more when the connection failed or the answer was <c>502</c>, <c>503</c> or
    /// <c>504</c>. Each attempt has its own client assertion, since Identity may refuse one it has seen.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(
        HttpClient http,
        IEnumerable<KeyValuePair<string, string>> fields,
        CancellationToken cancellationToken)
    {
        for (var retried = false; ; retried = true)
        {
            using var form = new FormUrlEncodedContent([.. fields, .. await AuthenticationAsync(cancellationToken)]);

            try
            {
                var response = await http.PostAsync($"{_options.IdentityUri.TrimEnd('/')}/connect/token", form, cancellationToken);

                if (retried || response.StatusCode is not (HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
                {
                    return response;
                }

                response.Dispose();
            }
            catch (HttpRequestException exception) when (!retried && Transient.Is(exception))
            {
            }

            await Task.Delay(RetryDelay * (0.5 + Random.Shared.NextDouble()), _time, cancellationToken);
        }
    }

    /// <summary>
    /// The <c>error</c> code of a refused token request (RFC 6749, section 5.2), or null when the answer has none.
    /// </summary>
    private static async Task<string?> ErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var refusal = await response.Content.ReadFromJsonAsync(ServiceClientJsonContext.Default.TokenRefusal, cancellationToken);
            return string.IsNullOrEmpty(refusal?.Error) ? null : refusal.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The secret context-token keys are derived with. The keys never leave this process, so one drawn at random when
    /// it starts serves, and nothing needs configuring.
    /// </summary>
    private static readonly CacheSecret ContextKeySecret = new(RandomNumberGenerator.GetBytes(CacheSecret.Length));

    /// <summary>
    /// A keyed digest of what a context token is for: the subject (or the service itself), and the context. The held
    /// tokens are keyed by it, so they never hold a person's token as a key.
    /// </summary>
    private static CacheKey ContextKey(ContextAssertion assertion, string? subjectToken) =>
        CacheKey.DeriveCacheKey(
            ContextKeySecret,
            subjectToken is null ? "service" : "subject",
            subjectToken ?? "",
            $"{assertion.Organization}",
            $"{assertion.User}",
            $"{assertion.Provider}",
            assertion.Context ?? "");

    /// <summary>
    /// Whether a JWT is a context token, by its JOSE type; read, never trusted (Identity verifies it).
    /// </summary>
    internal static bool IsContextToken(string token)
    {
        var dot = token.IndexOf('.', StringComparison.Ordinal);

        if (dot <= 0)
        {
            return false;
        }

        try
        {
            var header = token[..dot].Replace('-', '+').Replace('_', '/');
            header = header.PadRight(header.Length + ((4 - (header.Length % 4)) % 4), '=');
            using var json = JsonDocument.Parse(Convert.FromBase64String(header));

            return json.RootElement.TryGetProperty("typ", out var type)
                && type.ValueKind == JsonValueKind.String
                && string.Equals(type.GetString(), ContextToken.Type, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// When, after it is issued, a token is replaced: <see cref="BitwardenClientOptions.RefreshAt"/> of its lifetime.
    /// </summary>
    private TimeSpan Renewal(int lifetimeSeconds) => TimeSpan.FromSeconds(Math.Max(1, lifetimeSeconds * _options.RefreshAt));

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _stopping.Cancel();
        _assertion?.Dispose();
    }

    private sealed record HeldToken(string Token, DateTimeOffset RenewAt, DateTimeOffset UsableUntil);
}
