using System.Linq.Expressions;
using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// An expression reaches only the fields its resource publishes, and one the platform cannot run
/// is refused as the caller's mistake rather than failing as the service's.
/// </summary>
public sealed class QueryableQueryTests
{
    private static IQueryable<Row> Rows =>
        new[]
        {
            new Row { Name = "a", Count = 1, Active = true, Secret = "s1" },
            new Row { Name = "b", Count = 2, Active = false, Secret = "s2", Shade = Shade.DarkBlue },
        }.AsQueryable();

    // Read from a request and never checked against a resource, an expression could name any
    // property of the entity, including one the resource never publishes.
    [Fact]
    public void Matching_ExpressionReadFromARequestButNeverChecked_IsRefused()
    {
        var query = Read("""{ "in": [{ "var": "secret" }, "s"] }""");

        var actual = Assert.Throws<InvalidOperationException>(() => Rows.Matching(query).ToList());

        Assert.Equal("This expression was read from a request but never checked against the fields its resource marks filterable. Take it as a Search<T> on a [StandardSearch] operation, or as a bulk request on a [StandardBulkUpdate], [StandardBulkDelete] or [StandardBulkAction] one.", actual.Message);
    }

    [Fact]
    public void Matching_ExpressionParsedButNeverChecked_IsRefused()
    {
        using var document = JsonDocument.Parse("""{ "==": [{ "var": "secret" }, "s1"] }""");
        var query = Query.Parse(document.RootElement.Clone());

        var actual = Assert.Throws<InvalidOperationException>(() => Rows.Matching(query).ToList());

        Assert.Equal("This expression was read from a request but never checked against the fields its resource marks filterable. Take it as a Search<T> on a [StandardSearch] operation, or as a bulk request on a [StandardBulkUpdate], [StandardBulkDelete] or [StandardBulkAction] one.", actual.Message);
    }

    // Built from terms in code rather than read from text, it names the entity's own properties.
    [Fact]
    public void Matching_ExpressionBuiltInCode_NamesTheEntitysProperties()
    {
        using var literal = JsonDocument.Parse("\"b\"");
        var query = new Query
        {
            Root = new QueryTerm
            {
                Operator = QueryOperator.Equal,
                Terms =
                [
                    new QueryTerm { Operator = QueryOperator.Var, Field = "Name" },
                    new QueryTerm { Value = literal.RootElement.Clone() },
                ],
            },
        };

        Assert.Equal(["b"], Rows.Matching(query).Select(row => row.Name));
    }

    [Fact]
    public void Matching_CheckedExpression_Matches()
    {
        Assert.Equal(["b"], Rows.Matching(Checked("""{ "==": [{ "var": "count" }, 2] }""")).Select(row => row.Name));
    }

    [Theory]
    [InlineData("5", "/filter")]
    [InlineData("""{ "var": "name" }""", "/filter")]
    [InlineData("""{ "and": [{ "==": [{ "var": "name" }, "a"] }, 5] }""", "/filter/and/1")]
    [InlineData("""{ "or": [{ "var": "active" }, { "==": [{ "var": "name" }, "a"] }] }""", "/filter/or/0")]
    [InlineData("""{ "!": "a" }""", "/filter/!/0")]
    public void Parse_NotAComparisonWhereOneBelongs_IsRefusedAtIt(string filter, string pointer)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Read(filter));

        Assert.Equal("A filter here must be a condition: a comparison such as '==' or 'in' between a field and a value, or 'and', 'or' or '!' over conditions.", actual.Message);
        Assert.Equal(pointer, actual.Pointer);
    }

    [Fact]
    public void Parse_VarNamingNothing_IsRefused()
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Read("""{ "==": [{ "var": "" }, "a"] }"""));

        Assert.Equal("'var' must name a field as a string.", actual.Message);
        Assert.Equal("/filter/==/0", actual.Pointer);
    }

    [Theory]
    [InlineData("""{ ">": [{ "var": "name" }, "a"] }""", "name")]
    [InlineData("""{ "<=": [{ "var": "active" }, true] }""", "active")]
    public void Matching_OrderingAFieldThatHasNoOrder_IsRefused(string filter, string field)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal($"'{field}' cannot be ordered, so it can be compared only with '==', '!=' or 'in'.", actual.Message);
    }

    [Fact]
    public void Matching_OrderingANumber_Matches()
    {
        Assert.Equal(["b"], Rows.Matching(Checked("""{ ">": [{ "var": "count" }, 1] }""")).Select(row => row.Name));
    }

    [Theory]
    [InlineData("""{ "in": [{ "var": "count" }, [null]] }""")]
    [InlineData("""{ "in": [{ "var": "count" }, [1, null]] }""")]
    [InlineData("""{ "==": [{ "var": "count" }, null] }""")]
    public void Matching_NullAgainstAFieldThatCannotBeNull_IsRefused(string filter)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("null is not a value this field can hold, so nothing can be compared against it.", actual.Message);
    }

    [Fact]
    public void Matching_NullAgainstAFieldThatCanBe_Matches()
    {
        var rows = new[] { new Row { Name = "a", Score = null }, new Row { Name = "b", Score = 3 } }.AsQueryable();

        Assert.Equal(["a"], rows.Matching(Checked("""{ "in": [{ "var": "score" }, [null]] }""")).Select(row => row.Name));
    }

    [Fact]
    public void Matching_SubstringThatIsNotText_IsRefused()
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked("""{ "in": [{ "var": "name" }, 5] }""")).ToList());

        Assert.Equal("'in' looks for text in a text field, or for a field's value in a list.", actual.Message);
    }

    // A substring is looked for only in text: a string literal does not make a number one.
    [Fact]
    public void Matching_SubstringInAFieldThatIsNotText_IsRefused()
    {
        var actual = Assert.Throws<InvalidRequestException>(() =>
            Rows.Matching(Checked("""{ "in": [{ "var": "count" }, "1"] }""")).ToList());

        Assert.Equal("'in' looks for text in a text field, or for a field's value in a list.", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    // Half a surrogate pair is valid JSON but no text: refused as the caller's, not failed as ours.
    [Theory]
    [InlineData("""{ "==": [{ "var": "name" }, "\uD800"] }""")]
    [InlineData("""{ "in": [{ "var": "name" }, "\uD800"] }""")]
    [InlineData("""{ "in": [{ "var": "name" }, ["\uD800"]] }""")]
    [InlineData("""{ "==": [{ "var": "shade" }, "\uD800"] }""")]
    public void Matching_TextThatIsNotUtf16_IsRefused(string filter)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("\"\\uD800\" is not a value this field can be compared against.", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    // Each literal travels as a captured value, as a provider parameterizes it, not inlined in
    // the query: one plan whatever the caller asks for, and nothing of theirs in the SQL text.
    [Theory]
    [InlineData("""{ "==": [{ "var": "count" }, 2] }""")]
    [InlineData("""{ "<": [2, { "var": "count" }] }""")]
    [InlineData("""{ "==": [{ "var": "score" }, null] }""")]
    [InlineData("""{ "==": [{ "var": "shade" }, "DARK_BLUE"] }""")]
    [InlineData("""{ "in": [{ "var": "count" }, [1, 2]] }""")]
    [InlineData("""{ "in": [{ "var": "name" }, "b"] }""")]
    public void Matching_Literal_IsCapturedNotInlined(string filter)
    {
        var constants = new Constants();
        constants.Visit(Rows.Matching(Checked(filter)).Expression);

        Assert.DoesNotContain(constants.Found, constant => constant.Value is null or ValueType or string or Array);
    }

    [Theory]
    [InlineData("""{ "!=": [{ "var": "count" }, 1] }""", new[] { "b" })]
    [InlineData("""{ ">=": [{ "var": "count" }, 2] }""", new[] { "b" })]
    [InlineData("""{ "<": [{ "var": "count" }, 2] }""", new[] { "a" })]
    [InlineData("""{ "<=": [{ "var": "count" }, 2] }""", new[] { "a", "b" })]
    [InlineData("""{ "!": { "==": [{ "var": "name" }, "a"] } }""", new[] { "b" })]
    [InlineData("""{ "or": [{ "==": [{ "var": "name" }, "a"] }, { "==": [{ "var": "count" }, 2] }] }""", new[] { "a", "b" })]
    [InlineData("""{ "and": [{ "==": [{ "var": "active" }, true] }, { "==": [{ "var": "count" }, 2] }] }""", new string[0])]
    [InlineData("""{ "in": [{ "var": "count" }, [2, 3]] }""", new[] { "b" })]
    [InlineData("""{ "in": [{ "var": "name" }, "b"] }""", new[] { "b" })]
    [InlineData("""{ "==": [5, { "var": "count" }] }""", new string[0])]
    public void Matching_EachOperator_MatchesWhatItSays(string filter, string[] expected)
    {
        Assert.Equal(expected, Rows.Matching(Checked(filter)).Select(row => row.Name));
    }

    // The literal may come first or second, and each ordering reads as written: '2 < count' is
    // the rows whose count is above 2, not below it.
    [Theory]
    [InlineData("""{ "<": [{ "var": "count" }, 2] }""", new[] { "a" })]
    [InlineData("""{ "<": [2, { "var": "count" }] }""", new[] { "c" })]
    [InlineData("""{ "<=": [{ "var": "count" }, 2] }""", new[] { "a", "b" })]
    [InlineData("""{ "<=": [2, { "var": "count" }] }""", new[] { "b", "c" })]
    [InlineData("""{ ">": [{ "var": "count" }, 2] }""", new[] { "c" })]
    [InlineData("""{ ">": [2, { "var": "count" }] }""", new[] { "a" })]
    [InlineData("""{ ">=": [{ "var": "count" }, 2] }""", new[] { "b", "c" })]
    [InlineData("""{ ">=": [2, { "var": "count" }] }""", new[] { "a", "b" })]
    [InlineData("""{ "==": [2, { "var": "count" }] }""", new[] { "b" })]
    [InlineData("""{ "!=": [2, { "var": "count" }] }""", new[] { "a", "c" })]
    public void Matching_OrderingWithTheLiteralFirstOrSecond_ReadsAsWritten(string filter, string[] expected)
    {
        var rows = new[]
        {
            new Row { Name = "a", Count = 1 },
            new Row { Name = "b", Count = 2 },
            new Row { Name = "c", Count = 3 },
        }.AsQueryable();

        Assert.Equal(expected, rows.Matching(Checked(filter)).Select(row => row.Name));
    }

    [Fact]
    public void Matching_Enumeration_IsComparedByItsPublishedName()
    {
        Assert.Equal(["b"], Rows.Matching(Checked("""{ "==": [{ "var": "shade" }, "DARK_BLUE"] }""")).Select(row => row.Name));
    }

    [Theory]
    [InlineData("""{ "==": [{ "var": "shade" }, "DarkBlue"] }""", "\"DarkBlue\"")]
    [InlineData("""{ "==": [{ "var": "count" }, "x"] }""", "\"x\"")]
    [InlineData("""{ "in": [{ "var": "count" }, ["x"]] }""", "\"x\"")]
    [InlineData("""{ "==": [{ "var": "shade" }, 1] }""", "1")]
    [InlineData("""{ "==": [{ "var": "shade" }, true] }""", "true")]
    [InlineData("""{ "in": [{ "var": "shade" }, [1]] }""", "1")]
    public void Matching_LiteralTheFieldCannotHold_IsRefused(string filter, string literal)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal($"{literal} is not a value this field can be compared against.", actual.Message);
    }

    // A field whose type no converter reads is the service's choice, but no literal can match it.
    [Fact]
    public void Matching_FieldOfATypeWithNoConverter_IsRefused()
    {
        var actual = Assert.Throws<InvalidRequestException>(() =>
            Rows.Matching(Checked("""{ "==": [{ "var": "handle" }, 1] }""")).ToList());

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal("1 is not a value this field can be compared against.", actual.Message);
    }

    [Theory]
    [InlineData("""{ "and": { "==": [{ "var": "name" }, "a"] } }""", "'And' combines two or more terms, and was given 1.")]
    [InlineData("""{ "or": [] }""", "'Or' combines two or more terms, and was given 0.")]
    [InlineData("""{ "!": [{ "==": [{ "var": "name" }, "a"] }, { "==": [{ "var": "name" }, "b"] }] }""", "'!' negates exactly one term, and was given 2.")]
    [InlineData("""{ "==": [{ "var": "name" }] }""", "'Equal' compares exactly two operands, and was given 1.")]
    [InlineData("""{ "==": [{ "var": "name" }, "a", "b"] }""", "'Equal' compares exactly two operands, and was given 3.")]
    [InlineData("""{ "==": [{ "var": "name" }, { "var": "name" }] }""", "A comparison must be between one field and one value.")]
    [InlineData("""{ "==": [1, 2] }""", "A comparison must be between one field and one value.")]
    public void Matching_OperatorGivenTheWrongNumberOrKindOfOperands_IsRefused(string filter, string expected)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal(expected, actual.Message);
    }

    // A query built in code is the service's own; a mistake in it is a wiring error, not a 422.
    [Fact]
    public void Matching_ExpressionBuiltInCodeNamingNoSuchProperty_IsAWiringError()
    {
        using var literal = JsonDocument.Parse("\"b\"");
        var query = new Query
        {
            Root = new QueryTerm
            {
                Operator = QueryOperator.Equal,
                Terms = [new QueryTerm { Operator = QueryOperator.Var, Field = "nope" }, new QueryTerm { Value = literal.RootElement.Clone() }],
            },
        };

        var actual = Assert.Throws<InvalidOperationException>(() => Rows.Matching(query).ToList());

        Assert.Equal("Row has no property 'nope' to filter on. A query built by hand names the entity's own properties.", actual.Message);
    }

    [Fact]
    public void Matching_ExpressionCheckedForAResourceNamingAFieldItDoesNotFilterOn_IsAWiringError()
    {
        using var literal = JsonDocument.Parse("\"s\"");
        var query = new Query
        {
            Root = new QueryTerm
            {
                Operator = QueryOperator.Equal,
                Terms = [new QueryTerm { Operator = QueryOperator.Var, Field = "secret" }, new QueryTerm { Value = literal.RootElement.Clone() }],
            },
            Resource = typeof(Item),
        };

        var actual = Assert.Throws<InvalidOperationException>(() => Rows.Matching(query).ToList());

        Assert.Equal("'secret' is not a filterable field of the resource this query was validated for.", actual.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(QueryOperator.Var)]
    public void Matching_RootThatIsNotACondition_IsAWiringError(QueryOperator? root)
    {
        var query = new Query { Root = new QueryTerm { Operator = root, Field = "name" } };

        var actual = Assert.Throws<InvalidOperationException>(() => Rows.Matching(query).ToList());

        Assert.Equal($"'{root}' is not something a query can be narrowed by on its own.", actual.Message);
    }

    [Fact]
    public void Matching_NoSourceOrQuery_Throws()
    {
        var noSource = Assert.Throws<ArgumentNullException>(() => ((IQueryable<Row>)null!).Matching(Checked("""{ "==": [{ "var": "count" }, 2] }""")));

        Assert.Equal("source", noSource.ParamName);

        var noQuery = Assert.Throws<ArgumentNullException>(() => Rows.Matching(null!));

        Assert.Equal("query", noQuery.ParamName);
    }

    private static Query Read(string filter) => JsonSerializer.Deserialize<Query>(filter)!;

    private static Query Checked(string filter)
    {
        var query = Read(filter);
        ResourceFields.Require(query, typeof(Item));
        return query;
    }

    private sealed class Row
    {
        public string Name { get; set; } = "";

        public int Count { get; set; }

        public int? Score { get; set; }

        public bool Active { get; set; }

        public string Secret { get; set; } = "";

        public Shade Shade { get; set; }

        public nint Handle { get; set; }
    }

    /// <summary>
    /// Every constant in an expression tree.
    /// </summary>
    private sealed class Constants : ExpressionVisitor
    {
        public List<ConstantExpression> Found { get; } = [];

        protected override Expression VisitConstant(ConstantExpression node)
        {
            Found.Add(node);
            return base.VisitConstant(node);
        }
    }

    public enum Shade
    {
        Light,
        DarkBlue,
    }

    private sealed record Item : Resource
    {
        [Filterable]
        public string? Name { get; init; }

        [Filterable]
        public int Count { get; init; }

        [Filterable]
        public int? Score { get; init; }

        [Filterable]
        public bool Active { get; init; }

        [Filterable]
        public Shade Shade { get; init; }

        [Filterable]
        public nint Handle { get; init; }
    }
}
