using System.Linq.Expressions;
using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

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
        var query = Read("""{ "in": ["s", { "var": "secret" }] }""");

        var actual = Assert.Throws<InvalidOperationException>(() => Rows.Matching(query).ToList());

        Assert.Equal("This expression was read from a request but never checked against the fields its resource marks filterable. Take it as a Search<T> on a [StandardSearch] operation, or as a bulk request on a [StandardBulkUpdate], [StandardBulkDelete] or [StandardBulkAction] one.", actual.Message);
    }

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

    [Theory]
    [ClassData(typeof(OperandsThatAreNotConditions))]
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
    [ClassData(typeof(FieldsWithNoOrder))]
    public void Matching_OrderingAFieldThatHasNoOrder_IsRefused(string filter, string field)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal($"'{field}' cannot be ordered, so it can be compared only with '==', '!=' or 'in'.", actual.Message);
    }

    [Theory]
    [ClassData(typeof(NullsTheFieldCannotHold))]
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

    // A substring is looked for only in text: a string literal does not make a number one.
    [Theory]
    [ClassData(typeof(SubstringsThatAreNotText))]
    public void Matching_SubstringOfOrInSomethingThatIsNotText_IsRefused(string filter)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("'in' looks for text in a text field, or for a field's value in a list.", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    [Fact]
    public void Matching_TextInAField_IsTheRowsWhoseFieldHoldsIt()
    {
        var rows = new[] { new Row { Name = "abc" }, new Row { Name = "b" }, new Row { Name = "x" } }.AsQueryable();

        var actual = rows.Matching(Checked("""{ "in": ["b", { "var": "name" }] }""")).Select(row => row.Name);

        Assert.Equal(["abc", "b"], actual);
    }

    [Fact]
    public void Matching_AFieldInText_IsRefused()
    {
        var actual = Assert.Throws<InvalidRequestException>(
            () => Rows.Matching(Checked("""{ "in": [{ "var": "name" }, "b"] }""")).ToList());

        Assert.Equal("""'in' takes the text to look for first, then the field: { "in": ["text", { "var": "field" }] }.""", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    // Half a surrogate pair is valid JSON but no text: refused as the caller's, not failed as ours.
    [Theory]
    [ClassData(typeof(HalfSurrogatePairs))]
    public void Matching_TextThatIsNotUtf16_IsRefused(string filter)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("The filter compares a field against a value the field cannot hold.", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    [Theory]
    [ClassData(typeof(TextWithANul))]
    public void Matching_TextWithANul_IsRefused(string filter)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("The filter compares a field against a value the field cannot hold.", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    [Theory]
    [InlineData("2026-01-01")]
    [InlineData("2026-01-01T00:00:00")]
    [InlineData("2026-01-01T00:00:00Z")]
    [InlineData("2026-01-01T02:00:00+02:00")]
    public void Matching_Date_IsComparedInUtc(string date)
    {
        var seen = Assert.IsType<DateTimeOffset>(Compared($$"""{ "==": [{ "var": "seen" }, "{{date}}"] }"""));
        var stored = Assert.IsType<DateTime>(Compared($$"""{ "==": [{ "var": "stored" }, "{{date}}"] }"""));

        Assert.Equal(new DateTime(2026, 1, 1), seen.DateTime);
        Assert.Equal(TimeSpan.Zero, seen.Offset);
        Assert.Equal(new DateTime(2026, 1, 1), stored);
        Assert.Equal(DateTimeKind.Utc, stored.Kind);
    }

    [Theory]
    [InlineData("seen", "")]
    [InlineData("seen", "yesterday")]
    [InlineData("seen", "2026-02-30")]
    [InlineData("seen", "0001-01-01T00:00:00+05:00")]
    [InlineData("stored", "")]
    [InlineData("stored", "yesterday")]
    [InlineData("stored", "2026-02-30")]
    [InlineData("stored", "0001-01-01T00:00:00+05:00")]
    public void Matching_TextThatIsNoDate_IsRefused(string field, string date)
    {
        var actual = Assert.Throws<InvalidRequestException>(
            () => Rows.Matching(Checked($$"""{ "==": [{ "var": "{{field}}" }, "{{date}}"] }""")).ToList());

        Assert.Equal("The filter compares a field against a value the field cannot hold.", actual.Message);
    }

    [Theory]
    [InlineData("or", "==", new[] { "1", "2", "3", "4", "5", "6", "7" })]
    [InlineData("and", "!=", new[] { "0", "8" })]
    public void Matching_ManyTerms_EachCounts(string join, string comparison, string[] expected)
    {
        var rows = Enumerable.Range(0, 9).Select(count => new Row { Name = $"{count}", Count = count }).AsQueryable();
        var terms = Enumerable.Range(1, 7).Select(count => $$"""{ "{{comparison}}": [{ "var": "count" }, {{count}}] }""");

        var actual = rows.Matching(Checked($$"""{ "{{join}}": [{{string.Join(',', terms)}}] }"""));

        Assert.Equal(expected, actual.Select(row => row.Name));
    }

    [Fact]
    public void Matching_ManyTerms_AreJoinedAsABalancedTree()
    {
        var terms = Enumerable.Repeat("""{ "==": [{ "var": "count" }, 1] }""", 64);

        Assert.Equal(6, Depth(Predicate($$"""{ "or": [{{string.Join(',', terms)}}] }""")));
    }

    // Each literal travels as a captured value, as a provider parameterizes it, not inlined in
    // the query: one plan whatever the caller asks for, and nothing of theirs in the SQL text.
    [Theory]
    [ClassData(typeof(EachKindOfLiteral))]
    public void Matching_Literal_IsCapturedNotInlined(string filter)
    {
        var constants = new Constants();
        constants.Visit(Rows.Matching(Checked(filter)).Expression);

        Assert.DoesNotContain(constants.Found, constant => constant.Value is null or ValueType or string or Array);
    }

    [Theory]
    [ClassData(typeof(EachOperator))]
    public void Matching_EachOperator_MatchesWhatItSays(string filter, string[] expected)
    {
        Assert.Equal(expected, Rows.Matching(Checked(filter)).Select(row => row.Name));
    }

    // The literal may come first or second, and each ordering reads as written: '2 < count' is
    // the rows whose count is above 2, not below it.
    [Theory]
    [ClassData(typeof(EachOrder))]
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
    [ClassData(typeof(LiteralsTheFieldCannotHold))]
    public void Matching_LiteralTheFieldCannotHold_IsRefused(string filter)
    {
        var actual = Assert.Throws<InvalidRequestException>(() => Rows.Matching(Checked(filter)).ToList());

        Assert.Equal("/filter", actual.Pointer);
        Assert.Equal("The filter compares a field against a value the field cannot hold.", actual.Message);
    }

    [Theory]
    [ClassData(typeof(WrongOperands))]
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

    private static Expression Predicate(string filter)
    {
        var where = (MethodCallExpression)Rows.Matching(Checked(filter)).Expression;

        return ((LambdaExpression)((UnaryExpression)where.Arguments[1]).Operand).Body;
    }

    private static object? Compared(string filter) =>
        Expression.Lambda(((BinaryExpression)Predicate(filter)).Right).Compile().DynamicInvoke();

    private static int Depth(Expression expression) =>
        expression is BinaryExpression { NodeType: ExpressionType.OrElse } joined
            ? 1 + Math.Max(Depth(joined.Left), Depth(joined.Right))
            : 0;

    private static Query Read(string filter) => JsonSerializer.Deserialize<Query>(filter)!;

    private static Query Checked(string filter)
    {
        var query = Read(filter);
        query.Resource = typeof(Item);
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

        public DateTimeOffset Seen { get; set; }

        public DateTime Stored { get; set; }
    }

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

        [Filterable]
        public DateTimeOffset Seen { get; init; }

        [Filterable]
        public DateTime Stored { get; init; }
    }

    public sealed class OperandsThatAreNotConditions : TheoryData<string, string>
    {
        public OperandsThatAreNotConditions()
        {
            Add(new TheoryDataRow<string, string>(
                """
                5
                """,
                "/filter")
            { TestDisplayName = "A value" });
            Add(new TheoryDataRow<string, string>(
                """
                { "var": "name" }
                """,
                "/filter")
            { TestDisplayName = "A field" });
            Add(new TheoryDataRow<string, string>(
                """
                { "and": [{ "==": [{ "var": "name" }, "a"] }, 5] }
                """,
                "/filter/and/1")
            { TestDisplayName = "A value inside and" });
            Add(new TheoryDataRow<string, string>(
                """
                { "or": [{ "var": "active" }, { "==": [{ "var": "name" }, "a"] }] }
                """,
                "/filter/or/0")
            { TestDisplayName = "A field inside or" });
            Add(new TheoryDataRow<string, string>(
                """
                { "!": "a" }
                """,
                "/filter/!/0")
            { TestDisplayName = "A value inside not" });
        }
    }

    public sealed class EachOperator : TheoryData<string, string[]>
    {
        public EachOperator()
        {
            Add(new TheoryDataRow<string, string[]>(
                """
                { "!=": [{ "var": "count" }, 1] }
                """,
                ["b"])
            { TestDisplayName = "Not equal" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "!": { "==": [{ "var": "name" }, "a"] } }
                """,
                ["b"])
            { TestDisplayName = "Not" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "or": [{ "==": [{ "var": "name" }, "a"] }, { "==": [{ "var": "count" }, 2] }] }
                """,
                ["a", "b"])
            { TestDisplayName = "Or" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "and": [{ "==": [{ "var": "active" }, true] }, { "==": [{ "var": "count" }, 2] }] }
                """,
                [])
            { TestDisplayName = "And" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "in": [{ "var": "count" }, [2, 3]] }
                """,
                ["b"])
            { TestDisplayName = "In a list" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "in": ["b", { "var": "name" }] }
                """,
                ["b"])
            { TestDisplayName = "In text" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "==": [5, { "var": "count" }] }
                """,
                [])
            { TestDisplayName = "Equal with the value first" });
        }
    }

    public sealed class WrongOperands : TheoryData<string, string>
    {
        public WrongOperands()
        {
            Add(new TheoryDataRow<string, string>(
                """
                { "and": { "==": [{ "var": "name" }, "a"] } }
                """,
                "'and' combines two or more terms, and was given 1.")
            { TestDisplayName = "And with one term" });
            Add(new TheoryDataRow<string, string>(
                """
                { "or": [] }
                """,
                "'or' combines two or more terms, and was given 0.")
            { TestDisplayName = "Or with no terms" });
            Add(new TheoryDataRow<string, string>(
                """
                { "!": [{ "==": [{ "var": "name" }, "a"] }, { "==": [{ "var": "name" }, "b"] }] }
                """,
                "'!' negates exactly one term, and was given 2.")
            { TestDisplayName = "Not with two terms" });
            Add(new TheoryDataRow<string, string>(
                """
                { "==": [{ "var": "name" }] }
                """,
                "'==' compares exactly two operands, and was given 1.")
            { TestDisplayName = "Equal with one operand" });
            Add(new TheoryDataRow<string, string>(
                """
                { "==": [{ "var": "name" }, "a", "b"] }
                """,
                "'==' compares exactly two operands, and was given 3.")
            { TestDisplayName = "Equal with three operands" });
            Add(new TheoryDataRow<string, string>(
                """
                { "==": [{ "var": "name" }, { "var": "name" }] }
                """,
                "A comparison must be between one field and one value.")
            { TestDisplayName = "Two fields" });
            Add(new TheoryDataRow<string, string>(
                """
                { "==": [1, 2] }
                """,
                "A comparison must be between one field and one value.")
            { TestDisplayName = "Two values" });
        }
    }

    public sealed class FieldsWithNoOrder : TheoryData<string, string>
    {
        public FieldsWithNoOrder()
        {
            Add(new TheoryDataRow<string, string>(
                """
                { ">": [{ "var": "name" }, "a"] }
                """,
                "name")
            { TestDisplayName = "Text" });
            Add(new TheoryDataRow<string, string>(
                """
                { "<=": [{ "var": "active" }, true] }
                """,
                "active")
            { TestDisplayName = "A bool" });
        }
    }

    public sealed class NullsTheFieldCannotHold : TheoryData<string>
    {
        public NullsTheFieldCannotHold()
        {
            Add(new TheoryDataRow<string>(
                """
                { "in": [{ "var": "count" }, [null]] }
                """)
            { TestDisplayName = "A list holding only null" });
            Add(new TheoryDataRow<string>(
                """
                { "in": [{ "var": "count" }, [1, null]] }
                """)
            { TestDisplayName = "A list holding null among values" });
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "count" }, null] }
                """)
            { TestDisplayName = "Null alone" });
        }
    }

    public sealed class SubstringsThatAreNotText : TheoryData<string>
    {
        public SubstringsThatAreNotText()
        {
            Add(new TheoryDataRow<string>(
                """
                { "in": [{ "var": "name" }, 5] }
                """)
            { TestDisplayName = "A number looked for in text" });
            Add(new TheoryDataRow<string>(
                """
                { "in": ["1", { "var": "count" }] }
                """)
            { TestDisplayName = "Text looked for in a number" });
        }
    }

    public sealed class HalfSurrogatePairs : TheoryData<string>
    {
        public HalfSurrogatePairs()
        {
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "name" }, "\uD800"] }
                """)
            { TestDisplayName = "Equal to text" });
            Add(new TheoryDataRow<string>(
                """
                { "in": ["\uD800", { "var": "name" }] }
                """)
            { TestDisplayName = "In text" });
            Add(new TheoryDataRow<string>(
                """
                { "in": [{ "var": "name" }, ["\uD800"]] }
                """)
            { TestDisplayName = "In a list" });
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "shade" }, "\uD800"] }
                """)
            { TestDisplayName = "Equal to an enumeration" });
        }
    }

    public sealed class TextWithANul : TheoryData<string>
    {
        public TextWithANul()
        {
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "name" }, "\u0000"] }
                """)
            { TestDisplayName = "Equal" });
            Add(new TheoryDataRow<string>(
                """
                { "in": ["\u0000", { "var": "name" }] }
                """)
            { TestDisplayName = "In text" });
            Add(new TheoryDataRow<string>(
                """
                { "in": [{ "var": "name" }, ["\u0000"]] }
                """)
            { TestDisplayName = "In a list" });
        }
    }

    public sealed class EachKindOfLiteral : TheoryData<string>
    {
        public EachKindOfLiteral()
        {
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "count" }, 2] }
                """)
            { TestDisplayName = "A number" });
            Add(new TheoryDataRow<string>(
                """
                { "<": [2, { "var": "count" }] }
                """)
            { TestDisplayName = "A number written first" });
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "score" }, null] }
                """)
            { TestDisplayName = "Null" });
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "shade" }, "DARK_BLUE"] }
                """)
            { TestDisplayName = "An enumeration" });
            Add(new TheoryDataRow<string>(
                """
                { "in": [{ "var": "count" }, [1, 2]] }
                """)
            { TestDisplayName = "A list" });
            Add(new TheoryDataRow<string>(
                """
                { "in": ["b", { "var": "name" }] }
                """)
            { TestDisplayName = "Text" });
        }
    }

    public sealed class EachOrder : TheoryData<string, string[]>
    {
        public EachOrder()
        {
            Add(new TheoryDataRow<string, string[]>(
                """
                { "<": [{ "var": "count" }, 2] }
                """,
                ["a"])
            { TestDisplayName = "Less than, field first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "<": [2, { "var": "count" }] }
                """,
                ["c"])
            { TestDisplayName = "Less than, value first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "<=": [{ "var": "count" }, 2] }
                """,
                ["a", "b"])
            { TestDisplayName = "Less than or equal, field first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "<=": [2, { "var": "count" }] }
                """,
                ["b", "c"])
            { TestDisplayName = "Less than or equal, value first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { ">": [{ "var": "count" }, 2] }
                """,
                ["c"])
            { TestDisplayName = "Greater than, field first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { ">": [2, { "var": "count" }] }
                """,
                ["a"])
            { TestDisplayName = "Greater than, value first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { ">=": [{ "var": "count" }, 2] }
                """,
                ["b", "c"])
            { TestDisplayName = "Greater than or equal, field first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { ">=": [2, { "var": "count" }] }
                """,
                ["a", "b"])
            { TestDisplayName = "Greater than or equal, value first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "==": [2, { "var": "count" }] }
                """,
                ["b"])
            { TestDisplayName = "Equal, value first" });
            Add(new TheoryDataRow<string, string[]>(
                """
                { "!=": [2, { "var": "count" }] }
                """,
                ["a", "c"])
            { TestDisplayName = "Not equal, value first" });
        }
    }

    public sealed class LiteralsTheFieldCannotHold : TheoryData<string>
    {
        public LiteralsTheFieldCannotHold()
        {
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "shade" }, "DarkBlue"] }
                """)
            { TestDisplayName = "An enumeration's C# name" });
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "count" }, "x"] }
                """)
            { TestDisplayName = "Text for a number" });
            Add(new TheoryDataRow<string>(
                """
                { "in": [{ "var": "count" }, ["x"]] }
                """)
            { TestDisplayName = "A list of text for a number" });
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "shade" }, 1] }
                """)
            { TestDisplayName = "A number for an enumeration" });
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "shade" }, true] }
                """)
            { TestDisplayName = "A bool for an enumeration" });
            Add(new TheoryDataRow<string>(
                """
                { "in": [{ "var": "shade" }, [1]] }
                """)
            { TestDisplayName = "A list of numbers for an enumeration" });
            // A field whose type no converter reads is the service's choice, but no literal can match it.
            Add(new TheoryDataRow<string>(
                """
                { "==": [{ "var": "handle" }, 1] }
                """)
            { TestDisplayName = "A field no converter reads" });
        }
    }
}
