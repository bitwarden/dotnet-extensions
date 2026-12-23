using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Idempotency.Tests;

/// <summary>
/// Keeps each entry logged.
/// </summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Recorded { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Recorded.Add((logLevel, formatter(state, exception)));
}
