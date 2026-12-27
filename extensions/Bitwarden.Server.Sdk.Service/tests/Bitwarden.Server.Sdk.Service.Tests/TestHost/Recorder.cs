using System.Collections.Concurrent;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public sealed class Recorder
{
    public ConcurrentQueue<IReadOnlyDictionary<string, string>> Downstream { get; } = new();

    public ConcurrentQueue<string?> TokenRequests { get; } = new();

    public ConcurrentQueue<Dictionary<string, string>> ContextExchanges { get; } = new();
}
