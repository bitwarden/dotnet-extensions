using System.Text.Json.Nodes;

namespace Bitwarden.Server.Sdk.Features;

/// <summary>
/// Checks feature status for the current request.
/// </summary>
public interface IFeatureService
{
    /// <summary>
    /// Checks whether a given feature is enabled.
    /// </summary>
    /// <param name="key">The key of the feature to check.</param>
    /// <param name="defaultValue">The default value for the feature.</param>
    /// <returns>True if the feature is enabled, otherwise false.</returns>
    bool IsEnabled(string key, bool defaultValue = false);

    /// <summary>
    /// Gets the integer variation of a feature.
    /// </summary>
    /// <param name="key">The key of the feature to check.</param>
    /// <param name="defaultValue">The default value for the feature.</param>
    /// <returns>The feature variation value.</returns>
    int GetIntVariation(string key, int defaultValue = 0);

    /// <summary>
    /// Gets the string variation of a feature.
    /// </summary>
    /// <param name="key">The key of the feature to check.</param>
    /// <param name="defaultValue">The default value for the feature.</param>
    /// <returns>The feature variation value.</returns>
    string? GetStringVariation(string key, string? defaultValue = null);

    /// <summary>
    /// Gets feature flag keys and their associated value if the feature flag name exists in <see cref="FeatureFlagOptions.KnownFlags"/>.
    /// </summary>
    /// <returns>A dictionary of feature keys and their values.</returns>
    IReadOnlyDictionary<string, JsonValue> GetAll();

    /// <summary>
    /// Gets every feature flag that is available to client-side SDKs, with its value for the current context.
    /// </summary>
    /// <remarks>
    /// A flag is available to client-side SDKs when "SDKs using client-side ID" is selected for it in LaunchDarkly.
    /// When no LaunchDarkly SDK key is configured, every flag in <see cref="FeatureFlagOptions.FlagValues"/> is
    /// returned. Only boolean, integer and string flags are returned.
    /// </remarks>
    /// <returns>A dictionary of feature keys and their values.</returns>
    IReadOnlyDictionary<string, JsonValue> GetAllClientFlags();
}
