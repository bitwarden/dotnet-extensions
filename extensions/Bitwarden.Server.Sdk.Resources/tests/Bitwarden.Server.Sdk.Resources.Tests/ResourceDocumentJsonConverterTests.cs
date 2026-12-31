using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class ResourceDocumentJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new ResourceDocumentJsonConverterFactory() },
    };

    [Fact]
    public void Read_Enveloped_IdAndAttributesOnTheRecord()
    {
        var actual = Read("""{"data":{"id":"w-1","type":"widget","attributes":{"name":"fake"}}}""");

        Assert.Equal("w-1", actual.Data.Id);
        Assert.Equal("widget", actual.Data.Type);
        Assert.Equal("fake", actual.Data.Name);
    }

    [Fact]
    public void Read_NotAnObject_Refused()
    {
        var actual = Assert.Throws<JsonException>(() => Read("[1]"));

        Assert.Equal("A resource document must be a JSON object.", actual.Message);
    }

    [Theory]
    [ClassData(typeof(BodiesWithoutAType))]
    public void Read_TypeMissingOrNotAString_RefusedAtTheType(string body)
    {
        var actual = Assert.Throws<ResourceContractException>(() => Read(body));

        Assert.Equal("/data/type", actual.Pointer);
        Assert.Equal("A resource must declare \"type\": \"widget\".", actual.Message);
    }

    // Otherwise a caller could post a gadget and be told it created a widget.
    [Theory]
    [InlineData("gadget")]
    [InlineData("Widget")]
    public void Read_AnotherType_RefusedAtTheType(string declared)
    {
        var actual = Assert.Throws<ResourceContractException>(() => Read($$"""{ "data": { "type": "{{declared}}", "attributes": {} } }"""));

        Assert.Equal("/data/type", actual.Pointer);
        Assert.Equal($"A resource of type 'widget' was expected, but '{declared}' was declared.", actual.Message);
    }

    [Fact]
    public void Read_NoData_Refused()
    {
        Assert.ThrowsAny<JsonException>(() => Read("{}"));
    }

    [Fact]
    public void Read_RepeatedName_Refused()
    {
        var actual = Assert.Throws<JsonException>(() => Read(
            """{"data":{"type":"widget","attributes":{"name":"a","name":"b"}}}"""));

        Assert.Equal("A resource document must not repeat a member's name or hold text that is not valid Unicode.", actual.Message);
    }

    public sealed class BodiesWithoutAType : TheoryData<string>
    {
        public BodiesWithoutAType()
        {
            Add(new TheoryDataRow<string>(
                """
                {"data":{"attributes":{}}}
                """)
            { TestDisplayName = "Missing" });

            Add(new TheoryDataRow<string>(
                """
                {"data":{"type":7,"attributes":{}}}
                """)
            { TestDisplayName = "A number" });

            Add(new TheoryDataRow<string>(
                """
                {"data":{"type":null,"attributes":{}}}
                """)
            { TestDisplayName = "Null" });
        }
    }

    private static ResourceDocument<Widget> Read(string json) =>
        JsonSerializer.Deserialize<ResourceDocument<Widget>>(json, Options)!;

    public sealed record Widget : Resource
    {
        public string? Name { get; init; }
    }
}
