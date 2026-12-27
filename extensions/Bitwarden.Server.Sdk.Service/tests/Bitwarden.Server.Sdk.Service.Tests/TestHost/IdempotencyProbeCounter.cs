namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public sealed class IdempotencyProbeCounter
{
    private int _count;

    public int Count => _count;

    public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Increment() => Interlocked.Increment(ref _count);
}
