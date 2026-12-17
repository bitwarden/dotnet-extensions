using System.Collections.Concurrent;
using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Features;
using LaunchDarkly.Sdk.Server;
using LaunchDarkly.Sdk.Server.Integrations;
using LaunchDarkly.Sdk.Server.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Bitwarden.Server.Sdk.UnitTests.Features;

public class LaunchDarklyClientProviderTests : IDisposable
{
    private const string ProviderCategory = "Bitwarden.Server.Sdk.Features.LaunchDarklyClientProvider";

    private readonly TestOptionsMonitor _featureFlagOptions = new(new FeatureFlagOptions());
    private readonly CapturingLoggerProvider _loggerProvider = new();
    private readonly LoggerFactory _loggerFactory;
    private readonly TestData _dataSource = TestData.DataSource();
    private readonly List<Configuration> _createdConfigurations = [];

    public LaunchDarklyClientProviderTests()
    {
        _loggerFactory = new LoggerFactory([_loggerProvider]);
    }

    public void Dispose()
    {
        _loggerFactory.Dispose();
    }

    [Fact]
    public void Constructor_DoesNotCreateClient()
    {
        using var provider = CreateProvider();

        Assert.Empty(_createdConfigurations);
    }

    [Fact]
    public void Get_CreatesClientOnce()
    {
        using var provider = CreateProvider();

        var firstClient = provider.Get();
        var secondClient = provider.Get();

        Assert.Same(firstClient, secondClient);
        Assert.Single(_createdConfigurations);
    }

    [Fact]
    public void OptionsChange_BeforeGet_DoesNotCreateClient()
    {
        using var provider = CreateProvider();

        _featureFlagOptions.Set(new FeatureFlagOptions { LaunchDarkly = { SdkKey = "sdk-changed" } });

        Assert.Empty(_createdConfigurations);

        provider.Get();

        var configuration = Assert.Single(_createdConfigurations);
        Assert.Equal("sdk-changed", configuration.SdkKey);
    }

    [Fact]
    public void OptionsChange_AfterGet_RebuildsClient()
    {
        using var provider = CreateProvider();
        var firstClient = provider.Get();

        _featureFlagOptions.Set(new FeatureFlagOptions { LaunchDarkly = { SdkKey = "sdk-changed" } });
        var secondClient = provider.Get();

        Assert.NotSame(firstClient, secondClient);
        Assert.Equal(2, _createdConfigurations.Count);
        Assert.Equal("sdk-changed", _createdConfigurations[1].SdkKey);
    }

    [Fact]
    public void Dispose_WithoutClient_DoesNotCreateOne()
    {
        var provider = CreateProvider();

        provider.Dispose();

        Assert.Empty(_createdConfigurations);
    }

    [Fact]
    public async Task StatusInterrupted_LogsWarning()
    {
        using var provider = CreateProvider();
        provider.Get();

        _dataSource.UpdateStatus(DataSourceState.Interrupted, DataSourceStatus.ErrorInfo.FromHttpError(503, true));

        var entry = await WaitForProviderLogAsync(eventId: 5);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(
            "The LaunchDarkly connection is interrupted: ErrorResponse (HTTP 503). Flags use their last known values, or their defaults if none were received, until the SDK reconnects.",
            entry.Message);
    }

    [Fact]
    public async Task StatusInterrupted_NetworkError_LogsErrorMessage()
    {
        using var provider = CreateProvider();
        provider.Get();

        _dataSource.UpdateStatus(DataSourceState.Interrupted, DataSourceStatus.ErrorInfo.FromException(new IOException("Connection reset"), true));

        var entry = await WaitForProviderLogAsync(eventId: 5);
        Assert.Equal(
            "The LaunchDarkly connection is interrupted: NetworkError: Connection reset. Flags use their last known values, or their defaults if none were received, until the SDK reconnects.",
            entry.Message);
    }

    [Fact]
    public async Task StatusInterrupted_NoError_SaysSo()
    {
        using var provider = CreateProvider();
        provider.Get();

        _dataSource.UpdateStatus(DataSourceState.Interrupted, null);

        var entry = await WaitForProviderLogAsync(eventId: 5);
        Assert.Equal(
            "The LaunchDarkly connection is interrupted: no error details. Flags use their last known values, or their defaults if none were received, until the SDK reconnects.",
            entry.Message);
    }

    [Fact]
    public async Task StatusOff_LogsError()
    {
        using var provider = CreateProvider();
        provider.Get();

        _dataSource.UpdateStatus(DataSourceState.Off, DataSourceStatus.ErrorInfo.FromHttpError(401, false));

        var entry = await WaitForProviderLogAsync(eventId: 6);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal(
            "The LaunchDarkly connection is off and won't reconnect: ErrorResponse (HTTP 401). Flags return their default values. Check that Features:LaunchDarkly:SdkKey is a valid server-side SDK key.",
            entry.Message);
    }

    [Fact]
    public async Task FailedAttemptBeforeFirstConnection_LogsWarningWithError()
    {
        using var provider = CreateProvider();
        provider.Get();

        // Before the first connection, LaunchDarkly keeps an interrupted attempt as Initializing with the error.
        _dataSource.UpdateStatus(DataSourceState.Initializing, null);
        _dataSource.UpdateStatus(DataSourceState.Interrupted, DataSourceStatus.ErrorInfo.FromHttpError(503, true));

        const string ExpectedMessage =
            "LaunchDarkly hasn't connected yet: ErrorResponse (HTTP 503). Flags return their default values until it does.";
        var entry = await WaitForProviderLogAsync(eventId: 8, message: ExpectedMessage);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain(ProviderLogs(), log => log.EventId == 5);
    }

    [Fact]
    public async Task StatusRecovered_LogsInformation()
    {
        using var provider = CreateProvider();
        provider.Get();

        _dataSource.UpdateStatus(DataSourceState.Interrupted, DataSourceStatus.ErrorInfo.FromHttpError(503, true));
        await WaitForProviderLogAsync(eventId: 5);
        _dataSource.UpdateStatus(DataSourceState.Valid, null);

        var entry = await WaitForProviderLogAsync(eventId: 7);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("The LaunchDarkly connection is working.", entry.Message);
    }

    [Fact]
    public void Get_ClientAlreadyOff_LogsError()
    {
        using var provider = CreateProvider(configuration =>
        {
            var client = CreateTestClient(configuration);

            // Wait for the client to deliver its own status event before the provider subscribes, so only the
            // provider's check of the starting status can log it.
            using var offDelivered = new ManualResetEventSlim();
            client.DataSourceStatusProvider.StatusChanged += (_, status) =>
            {
                if (status.State == DataSourceState.Off)
                {
                    offDelivered.Set();
                }
            };
            _dataSource.UpdateStatus(DataSourceState.Off, DataSourceStatus.ErrorInfo.FromHttpError(401, false));
            Assert.True(offDelivered.Wait(TimeSpan.FromSeconds(5)));

            return client;
        });

        provider.Get();

        var entry = Assert.Single(ProviderLogs(), log => log.EventId == 6);
        Assert.Equal(LogLevel.Error, entry.Level);
    }

    [Fact]
    public void Get_ClientValid_LogsNothing()
    {
        using var provider = CreateProvider();

        provider.Get();

        Assert.Empty(ProviderLogs());
    }

    private LaunchDarklyClientProvider CreateProvider(Func<Configuration, LdClient>? createClient = null)
    {
        var hostEnvironment = Substitute.For<IHostEnvironment>();
        hostEnvironment.ApplicationName.Returns("Bitwarden.Server.Sdk.Features.Tests");

        return new LaunchDarklyClientProvider(
            _featureFlagOptions,
            _loggerFactory,
            hostEnvironment,
            Substitute.For<IBitwardenEnvironment>(),
            createClient ?? CreateTestClient);
    }

    // Records the configuration the provider built, but returns an offline client on a data source the test controls,
    // so no test connects to LaunchDarkly.
    private LdClient CreateTestClient(Configuration configuration)
    {
        _createdConfigurations.Add(configuration);

        return new LdClient(Configuration.Builder("")
            .DataSource(_dataSource)
            .Events(Components.NoEvents)
            .Logging(Components.NoLogging)
            .Build());
    }

    private IEnumerable<LogEntry> ProviderLogs()
    {
        return _loggerProvider.Entries.Where(entry => entry.Category == ProviderCategory);
    }

    // LaunchDarkly delivers status events on another thread.
    private async Task<LogEntry> WaitForProviderLogAsync(int eventId, string? message = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var entry = ProviderLogs().FirstOrDefault(log => log.EventId == eventId && (message is null || log.Message == message));
            if (entry is not null)
            {
                return entry;
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException(message is null
            ? $"No log with event ID {eventId} was written within 5 seconds."
            : $"No log with event ID {eventId} and message \"{message}\" was written within 5 seconds.");
    }

    private sealed record LogEntry(string Category, LogLevel Level, int EventId, string Message);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName)
        {
            return new CapturingLogger(categoryName, Entries);
        }

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                return null;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue(new LogEntry(category, logLevel, eventId.Id, formatter(state, exception)));
            }
        }
    }

    private sealed class TestOptionsMonitor(FeatureFlagOptions currentValue) : IOptionsMonitor<FeatureFlagOptions>
    {
        private readonly List<Action<FeatureFlagOptions, string?>> _listeners = [];

        public FeatureFlagOptions CurrentValue { get; private set; } = currentValue;

        public FeatureFlagOptions Get(string? name)
        {
            return CurrentValue;
        }

        public IDisposable OnChange(Action<FeatureFlagOptions, string?> listener)
        {
            _listeners.Add(listener);
            return new Subscription(() => _listeners.Remove(listener));
        }

        public void Set(FeatureFlagOptions options)
        {
            CurrentValue = options;
            foreach (var listener in _listeners.ToList())
            {
                listener(options, null);
            }
        }

        private sealed class Subscription(Action unsubscribe) : IDisposable
        {
            public void Dispose()
            {
                unsubscribe();
            }
        }
    }
}
