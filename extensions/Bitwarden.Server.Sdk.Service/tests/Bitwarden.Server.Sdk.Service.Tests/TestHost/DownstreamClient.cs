namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public sealed class DownstreamClient(HttpClient http)
{
    public Task CallAsync(CancellationToken cancellationToken) => CallAsync("api/v1/things", cancellationToken);

    public async Task CallAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task WriteAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsync(path, new StringContent("{}"), cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
