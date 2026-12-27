using System.Text.Json;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class BulkTargetingTests
{
    [Fact]
    public void Atomicity_ByDefault_IsAllOrNothing()
    {
        BulkTargeting<Widget> actual = new BulkUpdate<Widget> { Update = new Dictionary<string, JsonElement>() };

        Assert.Equal(Atomicity.AllOrNothing, actual.Atomicity);
    }

    [Fact]
    public void Read_AtomicityInTheBody_IsIgnored()
    {
        BulkTargeting<Widget> actual = JsonSerializer.Deserialize<BulkDelete<Widget>>(
            """{ "ids": ["a"], "atomicity": "BestEffort" }""", JsonSerializerOptions.Web)!;

        Assert.Equal(Atomicity.AllOrNothing, actual.Atomicity);
    }

    public sealed record Widget : Resource;
}
