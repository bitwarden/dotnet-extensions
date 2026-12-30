using System.Text.Json;
using Bitwarden.Server.Sdk.Database;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.EntityFrameworkCore;

namespace Bitwarden.Server.Sdk.Resources.IntegrationTests.Querying;

public sealed class QueryableQueryDatabaseTests(GadgetDatabases databases)
{
    [Theory]
    [ClassData(typeof(EachFilter))]
    public async Task Matching_Filter_ReturnsTheRowsItDescribes(DatabaseProvider provider, string filter, int[] expected)
    {
        var actual = await MatchingAsync(provider, filter);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [ClassData(typeof(EachDatabase))]
    public async Task Matching_AsManyListValuesAsTheLimit_ReturnsTheRowsInTheList(DatabaseProvider provider)
    {
        var values = string.Join(',', Enumerable.Range(2, Query.MaxListValues));

        var actual = await MatchingAsync(provider, $$"""{ "in": [{ "var": "count" }, [{{values}}]] }""");

        Assert.Equal([2, 3], actual);
    }

    [Theory]
    [ClassData(typeof(EachDatabase))]
    public async Task Matching_AsManyTermsAsTheLimit_ReturnsTheRowsAnyOfThemMatch(DatabaseProvider provider)
    {
        // Each comparison is three terms: the operator, the field and the value.
        var comparisons = Enumerable.Range(2, (Query.MaxTerms - 1) / 3)
            .Select(value => $$"""{ "==": [{ "var": "count" }, {{value}}] }""");

        var actual = await MatchingAsync(provider, $$"""{ "or": [{{string.Join(',', comparisons)}}] }""");

        Assert.Equal([2, 3], actual);
    }

    private async Task<int[]> MatchingAsync(DatabaseProvider provider, string filter)
    {
        var query = JsonSerializer.Deserialize<Query>(filter)!;
        query.Resource = typeof(Gadget);

        await using var context = await databases.ContextAsync(provider);

        return await context.Gadgets
            .Matching(query)
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(TestContext.Current.CancellationToken);
    }

    public sealed class EachFilter : TheoryData<DatabaseProvider, string, int[]>
    {
        public EachFilter()
        {
            AddForEachDatabase(
                "Text equal",
                """
                { "==": [{ "var": "name" }, "bolt"] }
                """,
                [1]);
            AddForEachDatabase(
                "Text not equal",
                """
                { "!=": [{ "var": "name" }, "bolt"] }
                """,
                [2, 3]);
            AddForEachDatabase(
                "Text in text",
                """
                { "in": [{ "var": "name" }, "olt"] }
                """,
                [1, 3]);
            AddForEachDatabase(
                "A percent sign in text",
                """
                { "in": [{ "var": "name" }, "%"] }
                """,
                [3]);
            AddForEachDatabase(
                "An underscore in text",
                """
                { "in": [{ "var": "name" }, "_"] }
                """,
                [3]);
            AddForEachDatabase(
                "Text in a list",
                """
                { "in": [{ "var": "name" }, ["nut", "bolt"]] }
                """,
                [1, 2]);
            AddForEachDatabase(
                "A number equal",
                """
                { "==": [{ "var": "count" }, 2] }
                """,
                [2]);
            AddForEachDatabase(
                "A number not equal",
                """
                { "!=": [{ "var": "count" }, 2] }
                """,
                [1, 3]);
            AddForEachDatabase(
                "A number less than",
                """
                { "<": [{ "var": "count" }, 2] }
                """,
                [1]);
            AddForEachDatabase(
                "A number less than or equal",
                """
                { "<=": [{ "var": "count" }, 2] }
                """,
                [1, 2]);
            AddForEachDatabase(
                "A number greater than",
                """
                { ">": [{ "var": "count" }, 2] }
                """,
                [3]);
            AddForEachDatabase(
                "A number greater than or equal",
                """
                { ">=": [{ "var": "count" }, 2] }
                """,
                [2, 3]);
            AddForEachDatabase(
                "A number written first",
                """
                { "<": [2, { "var": "count" }] }
                """,
                [3]);
            AddForEachDatabase(
                "A number in a list",
                """
                { "in": [{ "var": "count" }, [1, 3]] }
                """,
                [1, 3]);
            AddForEachDatabase(
                "An empty list",
                """
                { "in": [{ "var": "count" }, []] }
                """,
                []);
            AddForEachDatabase(
                "Null",
                """
                { "==": [{ "var": "score" }, null] }
                """,
                [1]);
            AddForEachDatabase(
                "Not null",
                """
                { "!=": [{ "var": "score" }, null] }
                """,
                [2, 3]);
            AddForEachDatabase(
                "A field that can be null not equal to a value",
                """
                { "!=": [{ "var": "score" }, 5] }
                """,
                [1, 3]);
            AddForEachDatabase(
                "A field that can be null less than a value",
                """
                { "<": [{ "var": "score" }, 7] }
                """,
                [2]);
            AddForEachDatabase(
                "Null in a list",
                """
                { "in": [{ "var": "score" }, [null, 5]] }
                """,
                [1, 2]);
            AddForEachDatabase(
                "A bool",
                """
                { "==": [{ "var": "active" }, true] }
                """,
                [1, 3]);
            AddForEachDatabase(
                "An enumeration",
                """
                { "==": [{ "var": "shade" }, "DARK_BLUE"] }
                """,
                [2]);
            AddForEachDatabase(
                "An enumeration in a list",
                """
                { "in": [{ "var": "shade" }, ["DARK_BLUE"]] }
                """,
                [2]);
            AddForEachDatabase(
                "An identifier",
                """
                { "==": [{ "var": "owner" }, "22222222-2222-2222-2222-222222222222"] }
                """,
                [2]);
            AddForEachDatabase(
                "An identifier in a list",
                """
                { "in": [{ "var": "owner" }, ["11111111-1111-1111-1111-111111111111", "33333333-3333-3333-3333-333333333333"]] }
                """,
                [1, 3]);
            AddForEachDatabase(
                "A date and time in UTC",
                """
                { ">=": [{ "var": "stored" }, "2026-02-01T00:00:00Z"] }
                """,
                [2, 3]);
            AddForEachDatabase(
                "A date and time with an offset",
                """
                { "==": [{ "var": "stored" }, "2026-02-01T05:00:00+05:00"] }
                """,
                [2]);
            AddForEachDatabase(
                "A date and time with no offset",
                """
                { "==": [{ "var": "stored" }, "2026-02-01T00:00:00"] }
                """,
                [2]);
            AddForEachDatabase(
                "A date and time in a list",
                """
                { "in": [{ "var": "stored" }, ["2026-02-01T05:00:00+05:00"]] }
                """,
                [2]);
            AddForEachDatabase(
                "An instant in UTC",
                """
                { ">=": [{ "var": "seen" }, "2026-02-01T00:00:00Z"] }
                """,
                [2, 3]);
            AddForEachDatabase(
                "An instant with an offset",
                """
                { "==": [{ "var": "seen" }, "2026-02-01T05:00:00+05:00"] }
                """,
                [2]);
            AddForEachDatabase(
                "An instant with no offset",
                """
                { "==": [{ "var": "seen" }, "2026-02-01T00:00:00"] }
                """,
                [2]);
            AddForEachDatabase(
                "An instant in a list",
                """
                { "in": [{ "var": "seen" }, ["2026-02-01T05:00:00+05:00"]] }
                """,
                [2]);
            AddForEachDatabase(
                "And",
                """
                { "and": [{ "==": [{ "var": "active" }, true] }, { ">": [{ "var": "count" }, 1] }] }
                """,
                [3]);
            AddForEachDatabase(
                "Or",
                """
                { "or": [{ "==": [{ "var": "name" }, "nut"] }, { "==": [{ "var": "count" }, 3] }] }
                """,
                [2, 3]);
            AddForEachDatabase(
                "Not",
                """
                { "!": { "in": [{ "var": "name" }, "olt"] } }
                """,
                [2]);
        }

        private void AddForEachDatabase(string name, string filter, int[] expected)
        {
            foreach (var provider in Enum.GetValues<DatabaseProvider>())
            {
                Add(new TheoryDataRow<DatabaseProvider, string, int[]>(provider, filter, expected)
                {
                    TestDisplayName = $"{name}, {provider}",
                });
            }
        }
    }
}
