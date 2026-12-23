using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Tests;

/// <summary>
/// Reading a single-resource document: the envelope comes off, and a resource must declare the
/// one <c>type</c> the document carries, refused by a pointer to it otherwise.
/// </summary>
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
    [InlineData("""{"data":{"attributes":{}}}""")]
    [InlineData("""{"data":{"type":7,"attributes":{}}}""")]
    [InlineData("""{"data":{"type":null,"attributes":{}}}""")]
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

    private static ResourceDocument<Widget> Read(string json) =>
        JsonSerializer.Deserialize<ResourceDocument<Widget>>(json, Options)!;

    public sealed record Widget : Resource
    {
        public string? Name { get; init; }
    }
}
