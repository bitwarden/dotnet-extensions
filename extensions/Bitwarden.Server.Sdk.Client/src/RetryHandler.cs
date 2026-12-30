using Bitwarden.Server.Sdk.Idempotency;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// Tries a call again, at most <see cref="BitwardenClientOptions.Retries"/> times, when the callee wasn't there:
/// a connection that failed, or a <c>502</c>, <c>503</c> or <c>504</c> from in front of it (<see cref="Transient"/>); or
/// when it is still running an earlier attempt of the same keyed write (a <c>409</c> with <c>Retry-After</c>).
/// </summary>
/// <remarks>
/// <para>
/// Only a call that is safe to send twice: a <c>GET</c> or <c>HEAD</c>, or a write carrying an <c>Idempotency-Key</c>.
/// A write without a key is tried again only when its connection never opened (<see cref="Transient.NeverSent"/>).
/// </para>
/// <para>
/// Waits between attempts double from <see cref="BitwardenClientOptions.RetryDelay"/>, with jitter, all within the
/// call's one deadline. A failure past the last attempt is returned or thrown as it was. A failure to obtain the call's
/// token, an open circuit, and every answer the service gave itself are never retried.
/// </para>
/// </remarks>
/// <param name="retries">How many times to try again.</param>
/// <param name="delay">The first wait; each later one doubles it.</param>
/// <param name="time">The clock waits are kept by.</param>
internal sealed class RetryHandler(int retries, TimeSpan delay, TimeProvider time) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (retries <= 0)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var repeatable = Repeatable(request);

        // JsonContent serializes again on each send; a buffer gives the same bytes every time.
        if (request.Content is { } content)
        {
            await content.LoadIntoBufferAsync(cancellationToken);
        }

        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;

            try
            {
                response = await base.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException failure) when (attempt < retries && MaySendAgain(failure, repeatable))
            {
                await WaitAsync(attempt, cancellationToken);
                continue;
            }

            var stillRunning = Transient.StillRunning(request, response);

            if (!repeatable || attempt >= retries || !(stillRunning || Transient.Is(response)))
            {
                return response;
            }

            var asked = stillRunning ? Transient.RetryAfter(response, MaximumRetryAfter, time.GetUtcNow()) : TimeSpan.Zero;
            response.Dispose();
            await WaitAsync(attempt, cancellationToken, asked);
        }
    }

    private static bool Repeatable(HttpRequestMessage request) =>
        request.Method == HttpMethod.Get
        || request.Method == HttpMethod.Head
        || request.Headers.Contains(IdempotencyKeys.Header);

    private static bool MaySendAgain(HttpRequestException failure, bool repeatable) =>
        repeatable ? Transient.Is(failure) : Transient.NeverSent(failure);

    /// <summary>
    /// The longest <c>Retry-After</c> waited for.
    /// </summary>
    internal static readonly TimeSpan MaximumRetryAfter = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The wait before attempt <paramref name="attempt"/> + 2: the delay doubled per attempt, times 0.5 to 1.5, or what
    /// the callee asked if that is longer.
    /// </summary>
    private Task WaitAsync(int attempt, CancellationToken cancellationToken, TimeSpan asked = default)
    {
        var backOff = delay * Math.Pow(2, attempt) * (0.5 + Random.Shared.NextDouble());
        var wait = asked > backOff ? asked : backOff;

        return wait <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(wait, time, cancellationToken);
    }
}
