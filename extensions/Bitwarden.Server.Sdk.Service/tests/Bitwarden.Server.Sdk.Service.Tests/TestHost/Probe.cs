using Bitwarden.Server.Sdk.Resources;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public sealed record Probe : Resource
{
    [ReadOnly]
    public Guid? ActingUser { get; init; }

    public string? Note { get; init; }

    [Encrypted(10_000)]
    public string? Secret { get; init; }

    [ReadOnly]
    public string? Costly { get; init; }
}
