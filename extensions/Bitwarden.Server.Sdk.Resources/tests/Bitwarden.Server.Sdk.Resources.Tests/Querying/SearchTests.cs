using System.Text.Json;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class SearchTests
{
    [Fact]
    public void Read_Filter_IsAnExpressionReadFromText()
    {
        var actual = JsonSerializer.Deserialize<Search<Widget>>(
            """{ "filter": { "in": ["a", { "var": "name" }] } }""", JsonSerializerOptions.Web)!;

        Assert.Equal(QueryOperator.In, actual.Filter.Root.Operator);
        Assert.True(actual.Filter.ReadFromText);
    }

    [Fact]
    public void Read_NoFilter_IsRefused()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Search<Widget>>("{}", JsonSerializerOptions.Web));
    }

    public sealed record Widget : Resource;
}
