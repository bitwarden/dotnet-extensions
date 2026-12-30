using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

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

    [Fact]
    public void Read_Literal_OutlivesTheReader()
    {
        var actual = JsonSerializer.Deserialize<Query>("""{ "==": [{ "var": "name" }, "a"] }""")!;

        Assert.Equal("a", actual.Root.Terms[1].Value!.Value.GetString());
    }

    [Fact]
    public void Read_AsManyListValuesAsTheLimit_IsRead()
    {
        var actual = JsonSerializer.Deserialize<Query>(InLists(Query.MaxListValues - 1, 1))!;

        Assert.Equal(2, actual.Root.Terms.Count);
    }

    [Theory]
    [InlineData(Query.MaxListValues + 1, 0)]
    [InlineData(Query.MaxListValues, 1)]
    public void Read_MoreListValuesThanTheLimit_IsRefusedAtTheFilter(int first, int second)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => JsonSerializer.Deserialize<Query>(InLists(first, second)));

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal("An expression's 'in' lists may hold at most 1000 values between them.", actual.Message);
    }

    [Fact]
    public void Write_IsNotSupported()
    {
        var query = JsonSerializer.Deserialize<Query>("""{ "==": [{ "var": "name" }, "a"] }""")!;

        var actual = Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(query));

        // The serializer adds where it was writing and keeps the converter's own refusal inside.
        Assert.Equal("A query is something a caller sends, never something a service returns.", actual.InnerException?.Message);
    }

    private static string InLists(int first, int second) =>
        $$"""{ "or": [{{InList(first)}}, {{InList(second)}}] }""";

    private static string InList(int values) =>
        $$"""{ "in": [{ "var": "count" }, [{{string.Join(',', Enumerable.Range(0, values))}}]] }""";
}
