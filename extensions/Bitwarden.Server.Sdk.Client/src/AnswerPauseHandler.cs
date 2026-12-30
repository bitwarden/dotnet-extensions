namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// Limits how long a read of a successful answer's body waits for more of it.
/// </summary>
/// <remarks>
/// Must be outside <see cref="ServiceFaultHandler"/>, whose deadline ends when the answer's headers arrive.
/// </remarks>
/// <param name="service">The service this client calls, for what the caller is told.</param>
/// <param name="limit">The longest wait.</param>
/// <param name="time">The clock waits are kept by.</param>
internal sealed class AnswerPauseHandler(string service, TimeSpan limit, TimeProvider time) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        var answered = response.Content;
        var body = await answered.ReadAsStreamAsync(cancellationToken);

        response.Content = new StreamContent(new PauseLimitedStream(body, answered, service, limit, time));
        foreach (var header in answered.Headers)
        {
            response.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        return response;
    }
}
