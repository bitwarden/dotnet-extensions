using System.Text.Json.Nodes;
using LaunchDarkly.Sdk;
using LaunchDarkly.Sdk.Server;
using LaunchDarkly.Sdk.Server.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Features;

internal sealed class LaunchDarklyFeatureService : IFeatureService
{
    private readonly ILdClient _ldClient;
    private readonly IContextBuilder _contextBuilder;
    private readonly IOptionsMonitor<FeatureFlagOptions> _featureFlagOptions;
    private readonly ILogger<LaunchDarklyFeatureService> _logger;

    public LaunchDarklyFeatureService(
        ILaunchDarklyClientProvider launchDarklyClientProvider,
        IContextBuilder contextBuilder,
        IOptionsMonitor<FeatureFlagOptions> featureFlagOptions,
        ILogger<LaunchDarklyFeatureService> logger)
    {
        ArgumentNullException.ThrowIfNull(launchDarklyClientProvider);
        ArgumentNullException.ThrowIfNull(featureFlagOptions);
        ArgumentNullException.ThrowIfNull(logger);

        // Retrieving the ILdClient once in the constructor does mean that
        // we no longer receive possible changes to the clients during the
        // scope of this service, that's acceptible for now since it only changes
        // due to configuration updates which is only expected to be useful
        // in dev scenarios and getting the feature flag change on the next
        // request into the server is more than enough.
        _ldClient = launchDarklyClientProvider.Get();
        _contextBuilder = contextBuilder;
        _featureFlagOptions = featureFlagOptions;
        _logger = logger;
    }

    public bool IsEnabled(string key, bool defaultValue = false)
    {
        return _ldClient.BoolVariation(key, _contextBuilder.Build(), defaultValue);
    }

    public int GetIntVariation(string key, int defaultValue = 0)
    {
        return _ldClient.IntVariation(key, _contextBuilder.Build(), defaultValue);
    }

    public string GetStringVariation(string key, string? defaultValue = null)
    {
        return _ldClient.StringVariation(key, _contextBuilder.Build(), defaultValue);
    }

    public IReadOnlyDictionary<string, JsonValue> GetAll()
    {
        var flagsState = _ldClient.AllFlagsState(_contextBuilder.Build());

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
            ? _ldClient.AllFlagsState(context)
            : _ldClient.AllFlagsState(context, FlagsStateOption.ClientSideOnly);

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
