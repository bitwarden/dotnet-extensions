using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// A query is read from a request as an expression, marked as read from text so it cannot run
/// until checked against its resource, and is never written back.
/// </summary>
public sealed class QueryJsonConverterTests
{
    [Fact]
    public void Read_Expression_IsParsedAndMarkedAsReadFromText()
    {
        var actual = JsonSerializer.Deserialize<Query>("""{ "==": [{ "var": "name" }, "a"] }""")!;

        Assert.Equal(QueryOperator.Equal, actual.Root.Operator);
        Assert.Equal("name", actual.Root.Terms[0].Field);
        Assert.True(actual.ReadFromText);
        Assert.Null(actual.Resource);
    }

    // Kept after the document it was read from is gone.
    [Fact]
    public void Read_Literal_OutlivesTheReader()
    {
        var actual = JsonSerializer.Deserialize<Query>("""{ "==": [{ "var": "name" }, "a"] }""")!;

        Assert.Equal("a", actual.Root.Terms[1].Value!.Value.GetString());
    }

    [Fact]
    public void Read_NotAnExpression_IsRefusedAtTheFilter()
    {
        var actual = Assert.Throws<InvalidRequestException>(() => JsonSerializer.Deserialize<Query>("5"));

        Assert.Equal("A filter here must be a condition: a comparison such as '==' or 'in' between a field and a value, or 'and', 'or' or '!' over conditions.", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    [Fact]
    public void Write_IsNotSupported()
    {
        var query = JsonSerializer.Deserialize<Query>("""{ "==": [{ "var": "name" }, "a"] }""")!;

        var actual = Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(query));

        // The serializer adds where it was writing and keeps the converter's own refusal inside.
        Assert.Equal("A query is something a caller sends, never something a service returns.", actual.InnerException?.Message);
    }
}
