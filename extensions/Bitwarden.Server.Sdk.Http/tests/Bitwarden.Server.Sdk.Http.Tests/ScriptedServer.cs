using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Bitwarden.Server.Sdk.Http.Tests;

internal sealed class ScriptedServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentQueue<string> _answers;
    private readonly ConcurrentQueue<string> _requestHeads = new();

    public ScriptedServer(params string[] statusLinesAndHeaders)
    {
        _answers = new ConcurrentQueue<string>(statusLinesAndHeaders);
        _listener.Start();
        _ = ServeAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public IReadOnlyList<string> RequestHeads => [.. _requestHeads];

    private async Task ServeAsync()
    {
        try
        {
            while (!_stopping.IsCancellationRequested)
            {
                using var connection = await _listener.AcceptTcpClientAsync(_stopping.Token);
                var stream = connection.GetStream();
                var reader = new StreamReader(stream, Encoding.ASCII);
                var head = new StringBuilder();
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(_stopping.Token)))
                {
                    head.Append(line).Append('\n');
                }

                _requestHeads.Enqueue(head.ToString());
                var answer = _answers.TryDequeue(out var next) ? next : "HTTP/1.1 200 OK";
                await stream.WriteAsync(
                    Encoding.ASCII.GetBytes($"{answer}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), _stopping.Token);
            }
        }
        catch (Exception) when (_stopping.IsCancellationRequested)
        {
            // Stopped.
        }
    }

    public void Dispose()
    {
        _stopping.Cancel();
        _listener.Stop();
        _stopping.Dispose();
    }
}
