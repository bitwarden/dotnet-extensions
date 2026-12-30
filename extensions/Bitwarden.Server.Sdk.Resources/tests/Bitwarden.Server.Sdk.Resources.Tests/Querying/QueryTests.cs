using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class QueryTests
{
    [Fact]
    public void Parse_OneTermPastTheLimit_IsRefusedAtTheFilter()
    {
        var atTheLimit = Not(Or(166));

        var actual = Assert.Throws<InvalidRequestException>(() => Parse(Not(atTheLimit)));

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal("An expression may hold at most 500 terms, counting every operator, field and literal.", actual.Message);
    }

    [Fact]
    public void Parse_AsManyTermsAsTheLimit_IsRead()
    {
        // Each comparison is three terms, and 'or' and '!' are one each.
        var query = Parse(Not(Or(166)));

        Assert.Equal(166, Assert.Single(query.Root.Terms).Terms.Count);
    }

    [Theory]
    [ClassData(typeof(NotOneOperator))]
    public void Parse_ObjectNotApplyingExactlyOneOperator_IsRefusedAtIt(string filter, string expected)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Parse(filter));

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal($"An expression must apply exactly one operator, and this one {expected}.", actual.Message);
    }

    [Fact]
    public void Parse_UnknownOperator_IsRefusedListingThePermittedOnes()
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Parse("""{ "and": [{ "like": [{ "var": "Name" }, "a"] }, { "==": [{ "var": "Name" }, "a"] }] }"""));

        Assert.Equal("/filter/and/0", actual.Pointer);
        Assert.Equal("'like' is not an operator a query may use. The permitted operators are 'var', '==', '!=', '>', '>=', '<', '<=', 'in', 'and', 'or', '!'.", actual.Message);
    }

    [Fact]
    public void Parse_AtAnotherPointer_RefusesAtIt()
    {
        using var document = JsonDocument.Parse("5");

        var actual = Assert.Throws<InvalidRequestException>(() => Query.Parse(document.RootElement, "/data/filter"));

        Assert.Equal("A filter here must be a condition: a comparison such as '==' or 'in' between a field and a value, or 'and', 'or' or '!' over conditions.", actual.Message);
        Assert.Equal("/data/filter", actual.Pointer);
    }

    private static string Or(int comparisons) =>
        $$"""{ "or": [{{string.Join(',', Enumerable.Range(0, comparisons).Select(index => $$"""{ "==": [{ "var": "Name" }, "n{{index}}"] }"""))}}] }""";

    private static string Not(string expression) => $$"""{ "!": {{expression}} }""";

    private static Query Parse(string filter)
    {
        using var document = JsonDocument.Parse(filter, new JsonDocumentOptions { MaxDepth = 64 });
        return Query.Parse(document.RootElement.Clone());
    }

    public sealed class NotOneOperator : TheoryData<string, string>
    {
        public NotOneOperator()
        {
            Add(new TheoryDataRow<string, string>(
                """
                {}
                """,
                "applies none")
            { TestDisplayName = "No operator" });

            Add(new TheoryDataRow<string, string>(
                """
                { "==": [{ "var": "Name" }, "a"], "!=": [{ "var": "Name" }, "b"] }
                """,
                "applies 2: '==', '!='")
            { TestDisplayName = "Two operators" });
        }
    }
}
