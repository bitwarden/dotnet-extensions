using System.Runtime.CompilerServices;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

// The test hosts are built in many places and each reads this variable at startup, so it is set before any test runs.
internal static class IdempotencySecretSetting
{
    [ModuleInitializer]
    internal static void Set() =>
        System.Environment.SetEnvironmentVariable("Idempotency__Secret", Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray()));
}
