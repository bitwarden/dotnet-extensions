using Bitwarden.Server.Sdk.Environment;
using LaunchDarkly.Logging;
using LaunchDarkly.Sdk;
using LaunchDarkly.Sdk.Server;
using LaunchDarkly.Sdk.Server.Integrations;
using LaunchDarkly.Sdk.Server.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Features;

internal interface ILaunchDarklyClientProvider
{
    ILdClient Get();
}

internal sealed class LaunchDarklyClientProvider : ILaunchDarklyClientProvider, IDisposable
{
    // This class exists to avoid registering ILdClient directly into DI. If LdClient were a singleton then
    // it would not be able to react to options changes but if it is registered as scoped then the DI sees that
    // it is disposable and will dispose it after every scope.

    private readonly IOptionsMonitor<FeatureFlagOptions> _featureFlagOptions;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<LaunchDarklyClientProvider> _logger;
    private readonly IHostEnvironment _hostEnvironment;
    private readonly IBitwardenEnvironment _environment;
    private readonly Func<Configuration, LdClient> _createClient;
    private readonly Lock _clientLock = new();
    private readonly IDisposable? _changeToken;

    private LdClient? _client;

    public LaunchDarklyClientProvider(
        IOptionsMonitor<FeatureFlagOptions> featureFlagOptions,
        ILoggerFactory loggerFactory,
        IHostEnvironment hostEnvironment,
        IBitwardenEnvironment environment)
        : this(featureFlagOptions, loggerFactory, hostEnvironment, environment, configuration => new LdClient(configuration))
    {
    }

    internal LaunchDarklyClientProvider(
        IOptionsMonitor<FeatureFlagOptions> featureFlagOptions,
        ILoggerFactory loggerFactory,
        IHostEnvironment hostEnvironment,
        IBitwardenEnvironment environment,
        Func<Configuration, LdClient> createClient)
    {
        _featureFlagOptions = featureFlagOptions;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<LaunchDarklyClientProvider>();
        _hostEnvironment = hostEnvironment;
        _environment = environment;
        _createClient = createClient;

        _changeToken = featureFlagOptions.OnChange(RebuildClient);
    }

    public ILdClient Get()
    {
        var client = Volatile.Read(ref _client);
        if (client is not null)
        {
            return client;
        }

        lock (_clientLock)
        {
            client = _client;
            if (client is null)
            {
                client = BuildClient(_featureFlagOptions.CurrentValue);
                Volatile.Write(ref _client, client);
            }

            return client;
        }
    }

    public void Dispose()
    {
        _changeToken?.Dispose();

        lock (_clientLock)
        {
            _client?.Dispose();
        }
    }

    private void RebuildClient(FeatureFlagOptions featureFlagOptions)
    {
        LdClient previousClient;

        lock (_clientLock)
        {
            // With no client yet, the first Get() builds one from the options current at that time.
            if (_client is null)
            {
                return;
            }

            previousClient = _client;
            Volatile.Write(ref _client, BuildClient(featureFlagOptions));
        }

        previousClient.Dispose();
    }

    private LdClient BuildClient(FeatureFlagOptions featureFlagOptions)
    {
        var applicationInfo = Components.ApplicationInfo()
            .ApplicationId(_hostEnvironment.ApplicationName)
            .ApplicationName(_hostEnvironment.ApplicationName);

        if (!string.IsNullOrEmpty(_environment.Version))
        {
            applicationInfo.ApplicationVersion(_environment.GitHash ?? _environment.Version)
                .ApplicationVersionName(_environment.Version);
        }

        var builder = Configuration.Builder(featureFlagOptions.LaunchDarkly.SdkKey)
            .Logging(Components.Logging().Adapter(Logs.CoreLogging(_loggerFactory)))
            .ApplicationInfo(applicationInfo);

        if (string.IsNullOrEmpty(featureFlagOptions.LaunchDarkly.SdkKey))
        {
            builder.DataSource(BuildDataSource(featureFlagOptions.FlagValues))
                .Events(Components.NoEvents);
        }

        var client = _createClient(builder.Build());
        WatchDataSourceStatus(client);
        return client;
    }

    private void WatchDataSourceStatus(LdClient client)
    {
        client.DataSourceStatusProvider.StatusChanged += (_, status) => LogDataSourceStatus(status);

        // Creating the client waits for it to connect, up to the configured start wait time, before this method can
        // subscribe, so a failure during that wait raised no event here.
        var startingStatus = client.DataSourceStatusProvider.Status;
        if (startingStatus.State != DataSourceState.Valid)
        {
            LogDataSourceStatus(startingStatus);
        }
    }

    private void LogDataSourceStatus(DataSourceStatus status)
    {
        switch (status.State)
        {
            case DataSourceState.Valid:
                _logger.LogDataSourceValid();
                break;
            // Until the first successful connection, LaunchDarkly reports each failed attempt as Initializing with the
            // error, not as Interrupted.
            case DataSourceState.Initializing:
                _logger.LogDataSourceInitializing(DescribeError(status.LastError));
                break;
            case DataSourceState.Interrupted:
                _logger.LogDataSourceInterrupted(DescribeError(status.LastError));
                break;
            case DataSourceState.Off:
                _logger.LogDataSourceOff(DescribeError(status.LastError));
                break;
        }
    }

    private static string DescribeError(DataSourceStatus.ErrorInfo? error)
    {
        if (error is not { } errorInfo)
        {
            return "no error details";
        }

        var description = errorInfo.StatusCode > 0
            ? $"{errorInfo.Kind} (HTTP {errorInfo.StatusCode})"
            : errorInfo.Kind.ToString();

        return string.IsNullOrEmpty(errorInfo.Message)
            ? description
            : $"{description}: {errorInfo.Message}";
    }

    private static TestData BuildDataSource(Dictionary<string, string> data)
    {
        // TODO: We could support updating just the test data source with
        // changes from the OnChange of options, we currently support it through creating
        // a whole new client but that could be pretty heavy just for flag
        // value changes.
        var source = TestData.DataSource();

        foreach (var (key, value) in data)
        {
            var flag = source.Flag(key);
            var valueSpan = value.AsSpan();
            if (bool.TryParse(valueSpan, out var boolValue))
            {
                flag.ValueForAll(LdValue.Of(boolValue));
            }
            else if (int.TryParse(valueSpan, out var intValue))
            {
                flag.ValueForAll(LdValue.Of(intValue));
            }
            else
            {
                flag.ValueForAll(LdValue.Of(value));
            }

            source.Update(flag);
        }

        return source;
    }
}
