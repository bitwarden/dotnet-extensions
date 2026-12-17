using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Features;

internal static partial class LoggerExtensions
{
    [LoggerMessage(1, LogLevel.Warning, "No endpoint set -- did you forget to call 'UseRouting()'?")]
    public static partial void LogNoEndpointWarning(this ILogger logger);

    [LoggerMessage(2, LogLevel.Debug, "Failed feature check {CheckName}", SkipEnabledCheck = true)]
    public static partial void LogFailedFeatureCheck(this ILogger logger, string checkName);

    [LoggerMessage(3, LogLevel.Warning, "No HttpContext available for the current feature flag check.")]
    public static partial void LogMissingHttpContext(this ILogger logger);

    [LoggerMessage(4, LogLevel.Warning, "LaunchDarkly flags state is invalid, returning empty flags")]
    public static partial void LogInvalidFlagsState(this ILogger logger);

    [LoggerMessage(5, LogLevel.Warning, "The LaunchDarkly connection is interrupted: {Error}. Flags use their last known values, or their defaults if none were received, until the SDK reconnects.")]
    public static partial void LogDataSourceInterrupted(this ILogger logger, string error);

    [LoggerMessage(6, LogLevel.Error, "The LaunchDarkly connection is off and won't reconnect: {Error}. Flags return their default values. Check that Features:LaunchDarkly:SdkKey is a valid server-side SDK key.")]
    public static partial void LogDataSourceOff(this ILogger logger, string error);

    [LoggerMessage(7, LogLevel.Information, "The LaunchDarkly connection is working.")]
    public static partial void LogDataSourceValid(this ILogger logger);

    [LoggerMessage(8, LogLevel.Warning, "LaunchDarkly hasn't connected yet: {Error}. Flags return their default values until it does.")]
    public static partial void LogDataSourceInitializing(this ILogger logger, string error);
}
