using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class BulkCreatedJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new ResourceDocumentJsonConverterFactory() },
    };

    [Fact]
    public void Write_LocalIdsEchoedBesideIdAndType()
    {
        var document = new BulkCreatedDocument<Widget>
        {
            Data = [new Widget { Id = "1", Name = "a" }, new Widget { Id = "2", Name = "b" }, new Widget { Id = "3" }],
            Meta = new Dictionary<string, object?> { ["affectedCount"] = 3 },
            LocalIds = ["one", null, "three"],
        };

        Assert.Equal(
            """{"data":[{"id":"1","type":"widget","lid":"one","attributes":{"name":"a"}},{"id":"2","type":"widget","attributes":{"name":"b"}},{"id":"3","type":"widget","lid":"three","attributes":{}}],"meta":{"affectedCount":3}}""",
            JsonSerializer.Serialize(document, Options));
    }

    [Fact]
    public void Write_NoLocalIds_PlainResources()
    {
        var document = new BulkCreatedDocument<Widget> { Data = [new Widget { Id = "1" }] };

        Assert.Equal("""{"data":[{"id":"1","type":"widget","attributes":{}}]}""", JsonSerializer.Serialize(document, Options));
    }

    [Fact]
    public void Write_FewerLocalIdsThanResources_OnlyThoseEchoed()
    {
        var document = new BulkCreatedDocument<Widget> { Data = [new Widget { Id = "1" }, new Widget { Id = "2" }], LocalIds = ["one"] };

        Assert.Equal(
            """{"data":[{"id":"1","type":"widget","lid":"one","attributes":{}},{"id":"2","type":"widget","attributes":{}}]}""",
            JsonSerializer.Serialize(document, Options));
    }

    [Fact]
    public void Write_ANullResource_NoLocalIdForIt()
    {
        var document = new BulkCreatedDocument<Widget> { Data = [null!, new Widget { Id = "2" }], LocalIds = ["one", "two"] };

        Assert.Equal(
            """{"data":[null,{"id":"2","type":"widget","lid":"two","attributes":{}}]}""",
            JsonSerializer.Serialize(document, Options));
    }

    public sealed record Widget : Resource
    {
        public string? Name { get; init; }
    }
}
