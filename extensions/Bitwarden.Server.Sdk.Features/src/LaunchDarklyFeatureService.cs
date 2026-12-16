using System.Text.Json.Nodes;
using LaunchDarkly.Sdk;
using LaunchDarkly.Sdk.Server;
using LaunchDarkly.Sdk.Server.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Features;

internal sealed class LaunchDarklyFeatureService : IFeatureService
{
    private readonly ILaunchDarklyClientProvider _launchDarklyClientProvider;
    private readonly IContextBuilder _contextBuilder;
    private readonly IOptionsMonitor<FeatureFlagOptions> _featureFlagOptions;
    private readonly ILogger<LaunchDarklyFeatureService> _logger;

    private ILdClient? _ldClient;

    public LaunchDarklyFeatureService(
        ILaunchDarklyClientProvider launchDarklyClientProvider,
        IContextBuilder contextBuilder,
        IOptionsMonitor<FeatureFlagOptions> featureFlagOptions,
        ILogger<LaunchDarklyFeatureService> logger)
    {
        ArgumentNullException.ThrowIfNull(launchDarklyClientProvider);
        ArgumentNullException.ThrowIfNull(featureFlagOptions);
        ArgumentNullException.ThrowIfNull(logger);

        _launchDarklyClientProvider = launchDarklyClientProvider;
        _contextBuilder = contextBuilder;
        _featureFlagOptions = featureFlagOptions;
        _logger = logger;
    }

    // Kept for the rest of the scope, so a client rebuilt after an options change is only used from the next scope on.
    // Options only change that way in development, so that is soon enough.
    private ILdClient Client => _ldClient ??= _launchDarklyClientProvider.Get();

    public bool IsEnabled(string key, bool defaultValue = false)
    {
        return Client.BoolVariation(key, _contextBuilder.Build(), defaultValue);
    }

    public int GetIntVariation(string key, int defaultValue = 0)
    {
        return Client.IntVariation(key, _contextBuilder.Build(), defaultValue);
    }

    public string GetStringVariation(string key, string? defaultValue = null)
    {
        return Client.StringVariation(key, _contextBuilder.Build(), defaultValue);
    }

    public IReadOnlyDictionary<string, JsonValue> GetAll()
    {
        var flagsState = Client.AllFlagsState(_contextBuilder.Build());

        var flagValues = new Dictionary<string, JsonValue>();

        if (!flagsState.Valid)
        {
            _logger.LogInvalidFlagsState();
            return flagValues;
        }

        foreach (var knownFlag in _featureFlagOptions.CurrentValue.KnownFlags)
        {
            AddFlagValue(flagValues, knownFlag, flagsState.GetFlagValueJson(knownFlag));
        }

        return flagValues;
    }

    public IReadOnlyDictionary<string, JsonValue> GetAllClientFlags()
    {
        var context = _contextBuilder.Build();

        // Without an SDK key, flags come from FlagValues through LaunchDarkly's TestData source, which can't mark a
        // flag as available to client-side SDKs. ClientSideOnly would drop every one of them.
        var flagsState = string.IsNullOrEmpty(_featureFlagOptions.CurrentValue.LaunchDarkly.SdkKey)
            ? Client.AllFlagsState(context)
            : Client.AllFlagsState(context, FlagsStateOption.ClientSideOnly);

        var flagValues = new Dictionary<string, JsonValue>();

        if (!flagsState.Valid)
        {
            _logger.LogInvalidFlagsState();
            return flagValues;
        }

        foreach (var (flagKey, ldValue) in flagsState.ToValuesJsonMap())
        {
            AddFlagValue(flagValues, flagKey, ldValue);
        }

        return flagValues;
    }

    private static void AddFlagValue(Dictionary<string, JsonValue> flagValues, string flagKey, LdValue ldValue)
    {
        switch (ldValue.Type)
        {
            case LdValueType.Bool:
                flagValues.Add(flagKey, (JsonValue)ldValue.AsBool);
                break;
            case LdValueType.Number:
                flagValues.Add(flagKey, (JsonValue)ldValue.AsInt);
                break;
            case LdValueType.String:
                flagValues.Add(flagKey, (JsonValue)ldValue.AsString);
                break;
        }
    }
}
