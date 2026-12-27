using Bitwarden.Server.Sdk.Environment.Setup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bitwarden.Server.Sdk.Service;

/// <summary>
/// Whether this process is part of a self-hosted install, read from <c>globalSettings:selfHosted</c>.
/// A service learns it from <c>IBitwardenEnvironment.SelfHosted</c>.
/// </summary>
/// <remarks>
/// Two steps: <c>appsettings.SelfHosted.json</c> is layered in, and <see cref="SelfHostDetails"/> is bound from the
/// setting.
/// </remarks>
internal static class SelfHosting
{
    /// <summary>
    /// The setting that marks a self-hosted install.
    /// </summary>
    public const string Key = "globalSettings:selfHosted";

    /// <summary>
    /// The self-hosted install's flavor.
    /// </summary>
    public const string FlavorKey = "globalSettings:selfHostFlavor";

    private const string SettingsFile = "appsettings.SelfHosted.json";

    /// <summary>
    /// When self-hosted, adds <c>appsettings.SelfHosted.json</c> (optional) right after
    /// <c>appsettings.{Environment}.json</c>, so it overrides the service's own settings and is overridden by user secrets,
    /// environment variables and the command line. Adds it once, however often it is called.
    /// </summary>
    public static void LayerSettings(IConfigurationManager configuration, IHostEnvironment environment)
    {
        var sources = ((IConfigurationBuilder)configuration).Sources;
        if (!configuration.GetValue(Key, false)
            || sources.Any(IsSettingsFile))
        {
            return;
        }

        var environmentSettings = $"appsettings.{environment.EnvironmentName}.json";
        var at = 0;
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i] is FileConfigurationSource { Path: var path } && path == environmentSettings)
            {
                at = i + 1;
                break;
            }
        }

        sources.Insert(at, new JsonConfigurationSource
        {
            Path = SettingsFile,
            Optional = true,
            ReloadOnChange = true,
        });
    }

    /// <summary>
    /// Whether <paramref name="source"/> is the <c>appsettings.SelfHosted.json</c> that <see cref="LayerSettings"/> adds.
    /// </summary>
    public static bool IsSettingsFile(IConfigurationSource source) =>
        source is JsonConfigurationSource { Path: SettingsFile };

    /// <summary>
    /// Binds <see cref="SelfHostDetails"/> from the setting.
    /// </summary>
    public static void AddDetails(IServiceCollection services) =>
        services.AddOptions<SelfHostDetails>()
            .Configure<IConfiguration>((details, configuration) =>
            {
                if (configuration.GetValue(Key, false))
                {
                    details.MakeSelfHost(configuration[FlavorKey] ?? "unknown");
                }
                else
                {
                    details.MakeCloud();
                }
            });
}
