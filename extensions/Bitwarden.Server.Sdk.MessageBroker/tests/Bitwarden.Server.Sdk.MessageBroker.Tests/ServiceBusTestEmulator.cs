namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

/// <summary>
/// The images the Azure Service Bus tests and benchmarks run, pinned by digest so every run pulls the same ones.
/// </summary>
internal static class ServiceBusTestEmulator
{
    /// <summary>
    /// The SQL Server image that stores the emulator's state.
    /// </summary>
    public static string SqlServerImage => "mcr.microsoft.com/mssql/server@sha256:8b39805405ae65bd6342cc9e848ee8fe33f7af819b85899654610c368ebfb901"; // 2025-CU11-GDR1 (17.0.5075.4)

    /// <summary>
    /// The Azure Service Bus emulator image.
    /// </summary>
    public static string EmulatorImage => "mcr.microsoft.com/azure-messaging/servicebus-emulator@sha256:5a96d893b245031740f7d46e0fe5ff282d24b78c4b7d761dd57590f3f010a9b3"; // 2.0.1
}
