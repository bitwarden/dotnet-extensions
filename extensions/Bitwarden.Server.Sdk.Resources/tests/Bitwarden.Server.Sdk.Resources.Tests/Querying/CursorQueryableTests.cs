using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class CursorQueryableTests
{
    private static readonly Sort ByName = Sort.By(SortBy.Ascending("Name"));

    // Two rows share a name, so the tie-break decides where the first page ends.
    private static readonly Row[] Collection =
    [
        new() { Id = 5, Name = "c" },
        new() { Id = 1, Name = "a" },
        new() { Id = 3, Name = "b", Shade = Shade.DarkBlue },
        new() { Id = 2, Name = "b" },
        new() { Id = 4, Name = "d", Shade = Shade.DarkBlue },
    ];

    [Fact]
    public void ToCursorPage_WalkedToTheEnd_ReturnsEveryRowOnceInOrder()
    {
        var seen = new List<int>();
        string? after = null;
        var pages = 0;

        do
        {
            var page = new CursorPage { Size = 2, After = after };
            var rows = Collection.AsQueryable().Page(page, ByName, row => row.Id).ToList();
            var paged = rows.ToCursorPage(page, ByName, row => row.Id, row => row.Id);

            seen.AddRange(paged.Items);
            after = paged.Cursor;
            pages++;
        }
        while (after is not null);

        Assert.Equal([1, 2, 3, 5, 4], seen);
        Assert.Equal(3, pages);
    }

    [Fact]
    public void ToCursorPage_LastPage_HasNoCursor()
    {
        var page = new CursorPage { Size = Collection.Length };
        var rows = Collection.AsQueryable().Page(page, ByName, row => row.Id).ToList();

        Assert.False(rows.ToCursorPage(page, ByName, row => row.Id, row => row.Id).HasMore);
    }

    [Fact]
    public void Page_CursorIssuedForAnotherSort_IsRefused()
    {
        var cursor = FirstCursor();

        var actual = Assert.Throws<InvalidCursorException>(() =>
            Collection.AsQueryable().Page(new CursorPage { Size = 2, After = cursor }, Sort.By(SortBy.Descending("Name")), row => row.Id).ToList());

        Assert.Equal("'page[after]' cannot be used: it was issued for a different sort. A cursor continues the order it was issued in.", actual.Message);
    }

    [Theory]
    [InlineData("not a cursor!")]
    [InlineData("e30")]
    [InlineData("W10")]
    public void Page_MalformedCursor_IsRefused(string cursor)
    {
        var actual = Assert.Throws<InvalidCursorException>(() => Next(cursor));

        Assert.Equal("'page[after]' cannot be used: it was not issued by this operation.", actual.Message);
    }

    [Theory]
    [ClassData(typeof(TamperedCursors))]
    public void Page_TamperedCursor_IsRefused(string json)
    {
        var actual = Assert.Throws<InvalidCursorException>(() => Next(Encode(json)));

        Assert.Equal("'page[after]' cannot be used: it was not issued by this operation.", actual.Message);
    }

    [Fact]
    public void Page_CursorEditedToSkipAhead_ContinuesFromWhereItSays()
    {
        // A cursor is not a secret: one a caller writes by hand pages its own rows from there.
        Assert.Equal([5, 4], Next(Encode("""{"s":"Name","k":["b",3]}""")).Select(row => row.Id));
    }

    // Providers disagree about where nulls sort, so the same cursor would mean different rows. Annotated as
    // nullable, a reference type holds null as surely as a Nullable<T> does.
    [Theory]
    [InlineData("Score")]
    [InlineData("Nickname")]
    public void Page_NullableSortField_IsAWiringError(string field)
    {
        var actual = Assert.Throws<InvalidOperationException>(() =>
            Collection.AsQueryable().Page(new CursorPage { Size = 2 }, Sort.By(SortBy.Ascending(field)), row => row.Id).ToList());

        Assert.Equal($"Row.{field} can be null, and cannot be paged by cursor: providers disagree about where nulls sort, so the same cursor would mean different things on each.", actual.Message);
    }

    [Fact]
    public void Page_FloatSortField_IsAWiringError()
    {
        var actual = Assert.Throws<InvalidOperationException>(() =>
            Collection.AsQueryable().Page(new CursorPage { Size = 2 }, Sort.By(SortBy.Ascending("Weight")), row => row.Id).ToList());

        Assert.Equal("Row.Weight is a float, and cannot be paged by cursor: MySQL does not match one against the value it returned, so a page would repeat rows.", actual.Message);
    }

    [Theory]
    [InlineData("Ratio", "1e999")]
    [InlineData("Ratio", "-1e999")]
    [InlineData("Grade", "\"\\u0000\"")]
    public void Page_CursorValueSomeDatabaseCannotHold_IsRefused(string field, string value)
    {
        var page = new CursorPage { Size = 2, After = Encode($$"""{"s":"{{field}}","k":[{{value}},1]}""") };

        var actual = Assert.Throws<InvalidCursorException>(() =>
            Collection.AsQueryable().Page(page, Sort.By(SortBy.Ascending(field)), row => row.Id).ToList());

        Assert.Equal("'page[after]' cannot be used: it was not issued by this operation.", actual.Message);
    }

    // '?' and '~' encode to '/' and '+' in plain base64.
    [Fact]
    public void ToCursorPage_NameEncodingToUnsafeCharacters_IssuesAUrlSafeCursorThatContinues()
    {
        Row[] rows = [new() { Id = 1, Name = "???~~~" }, new() { Id = 2, Name = "~~~~~~" }];
        var page = new CursorPage { Size = 1 };

        var cursor = rows.AsQueryable().Page(page, ByName, row => row.Id).ToList()
            .ToCursorPage(page, ByName, row => row.Id, row => row.Id).Cursor!;
        var next = rows.AsQueryable().Page(new CursorPage { Size = 1, After = cursor }, ByName, row => row.Id);

        Assert.Matches("^[A-Za-z0-9_-]+$", cursor);
        Assert.Contains('-', cursor);
        Assert.Contains('_', cursor);
        Assert.Equal([2], next.Select(row => row.Id));
    }

    [Fact]
    public void Page_NullableReferenceTieBreak_IsAWiringError()
    {
        var actual = Assert.Throws<InvalidOperationException>(() =>
            Collection.AsQueryable().Page(new CursorPage { Size = 2 }, ByName, row => row.Nickname).ToList());

        Assert.Equal("the tie-break of Row can be null, and cannot be paged by cursor: providers disagree about where nulls sort, so the same cursor would mean different things on each.", actual.Message);
    }

    // A key type no converter reads mints no cursor, so any cursor naming one was not issued here.
    [Fact]
    public void Page_CursorForAKeyWithNoConverter_IsRefused()
    {
        var page = new CursorPage { Size = 2, After = Encode("""{"s":"Handle","k":[1,1]}""") };

        var actual = Assert.Throws<InvalidCursorException>(() =>
            Collection.AsQueryable().Page(page, Sort.By(SortBy.Ascending("Handle")), row => row.Id).ToList());

        Assert.Equal("'page[after]' cannot be used: it was not issued by this operation.", actual.Message);
    }

    // The cursor's values travel as captured values, as a provider parameterizes them, not
    // inlined in the query.
    [Fact]
    public void Page_CursorValues_AreCapturedNotInlined()
    {
        var constants = new Constants();
        constants.Visit(Collection.AsQueryable()
            .Page(new CursorPage { Size = 5, After = Encode("""{"s":"Name","k":["b",3]}""") }, ByName, row => row.Id)
            .Expression);

        Assert.DoesNotContain(constants.Found, constant => constant.Value is "b" or 3);
    }

    [Fact]
    public void Page_NullableTieBreak_IsAWiringError()
    {
        var actual = Assert.Throws<InvalidOperationException>(() =>
            Collection.AsQueryable().Page(new CursorPage { Size = 2 }, ByName, row => (int?)row.Id).ToList());

        Assert.Equal("the tie-break of Row can be null, and cannot be paged by cursor: providers disagree about where nulls sort, so the same cursor would mean different things on each.", actual.Message);
    }

    [Fact]
    public void ToCursorPage_EnumerationSortField_ContinuesInItsOrder()
    {
        var byShade = Sort.By(SortBy.Descending("Shade"));
        var page = new CursorPage { Size = 2 };
        var first = Collection.AsQueryable().Page(page, byShade, row => row.Id).ToList()
            .ToCursorPage(page, byShade, row => row.Id, row => row.Id);

        var next = new CursorPage { Size = 10, After = first.Cursor };
        var rest = Collection.AsQueryable().Page(next, byShade, row => row.Id).Select(row => row.Id);

        Assert.Equal([3, 4], first.Items);
        Assert.Equal([1, 2, 5], rest);
    }

    [Theory]
    [InlineData("2026-02-01T00:00:00")]
    [InlineData("2026-02-01T00:00:00Z")]
    [InlineData("2026-02-01T02:00:00+02:00")]
    public void Page_InstantInACursor_IsReadInUtc(string instant)
    {
        var page = new CursorPage { Size = 2, After = Encode($$"""{"s":"Seen","k":["{{instant}}",1]}""") };
        var captured = new CapturedValues();

        captured.Visit(Collection.AsQueryable().Page(page, Sort.By(SortBy.Ascending("Seen")), row => row.Id).Expression);

        var seen = Assert.IsType<DateTimeOffset>(captured.Found[0]);
        Assert.Equal(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero), seen);
        Assert.Equal(TimeSpan.Zero, seen.Offset);
    }

    [Theory]
    [InlineData("2026-02-01T00:00:00", DateTimeKind.Unspecified)]
    [InlineData("2026-02-01T00:00:00Z", DateTimeKind.Utc)]
    [InlineData("2026-02-01T02:00:00+02:00", DateTimeKind.Utc)]
    public void Page_DateInACursor_IsNeverReadInLocalTime(string date, DateTimeKind kind)
    {
        var page = new CursorPage { Size = 2, After = Encode($$"""{"s":"Stored","k":["{{date}}",1]}""") };
        var captured = new CapturedValues();

        captured.Visit(Collection.AsQueryable().Page(page, Sort.By(SortBy.Ascending("Stored")), row => row.Id).Expression);

        var stored = Assert.IsType<DateTime>(captured.Found[0]);
        Assert.Equal(new DateTime(2026, 2, 1, 0, 0, 0, kind), stored);
        Assert.Equal(kind, stored.Kind);
    }

    [Fact]
    public void Page_SortByAPropertyTheEntityLacks_IsAWiringError()
    {
        var actual = Assert.Throws<InvalidOperationException>(() =>
            Collection.AsQueryable().Page(new CursorPage { Size = 2 }, Sort.By(SortBy.Ascending("Nope")), row => row.Id));

        Assert.Equal(
            "'Row' has no property 'Nope' to page by. A sort built by hand names the entity's own properties.",
            actual.Message);
    }

    [Fact]
    public void Page_SortForAResource_FieldTheResourceDoesNotSortBy_IsAWiringError()
    {
        var sort = Sort.For(typeof(Unsortable), [SortBy.Ascending("name")]);

        var actual = Assert.Throws<InvalidOperationException>(() =>
            Collection.AsQueryable().Page(new CursorPage { Size = 2 }, sort, row => row.Id));

        Assert.Equal("'name' is not a sortable field of the resource this sort was made for.", actual.Message);
    }

    // The comparison is built only when a cursor is given, so the first page of such a sort is not refused.
    [Fact]
    public void Page_CursorOverAFieldThatCannotBeCompared_IsAWiringError()
    {
        var page = new CursorPage { Size = 2, After = Encode("""{"s":"Link","k":["https://example.com/",1]}""") };

        var actual = Assert.Throws<InvalidOperationException>(() =>
            Collection.AsQueryable().Page(page, Sort.By(SortBy.Ascending("Link")), row => row.Id));

        Assert.Equal("Uri cannot be compared, so it cannot be paged by.", actual.Message);
    }

    private static List<Row> Next(string cursor) =>
        Collection.AsQueryable().Page(new CursorPage { Size = 2, After = cursor }, ByName, row => row.Id).ToList();

    private static string FirstCursor()
    {
        var page = new CursorPage { Size = 2 };
        var rows = Collection.AsQueryable().Page(page, ByName, row => row.Id).ToList();
        return rows.ToCursorPage(page, ByName, row => row.Id, row => row.Id).Cursor!;
    }

    private static string Encode(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class Row
    {
        public int Id { get; init; }

        public string Name { get; init; } = "";

        public int? Score { get; init; }

        public string? Nickname { get; init; }

        public nint Handle { get; init; }

        public Shade Shade { get; init; }

        public float Weight { get; init; }

        public double Ratio { get; init; }

        public char Grade { get; init; }

        public DateTimeOffset Seen { get; init; }

        public DateTime Stored { get; init; }

        public Uri Link { get; init; } = new("https://example.com/");
    }

    private sealed record Unsortable : Resource
    {
        public string? Name { get; init; }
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

    private sealed class CapturedValues : ExpressionVisitor
    {
        public List<object?> Found { get; } = [];

        protected override Expression VisitMember(MemberExpression node)
        {
            if (node is { Expression: ConstantExpression { Value: { } holder }, Member: PropertyInfo property })
            {
                Found.Add(property.GetValue(holder));
            }

            return base.VisitMember(node);
        }
    }

    public sealed class TamperedCursors : TheoryData<string>
    {
        public TamperedCursors()
        {
            Add(new TheoryDataRow<string>(
                """
                {"s":5,"k":["a",1]}
                """)
            { TestDisplayName = "Sort is a number" });

            Add(new TheoryDataRow<string>(
                """
                {"s":{"x":1},"k":["a",1]}
                """)
            { TestDisplayName = "Sort is an object" });

            Add(new TheoryDataRow<string>(
                """
                {"s":["Name"],"k":["a",1]}
                """)
            { TestDisplayName = "Sort is a list" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name"}
                """)
            { TestDisplayName = "Keys are missing" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","k":null}
                """)
            { TestDisplayName = "Keys are null" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","k":["a"]}
                """)
            { TestDisplayName = "A key is missing" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","k":["a",1,1]}
                """)
            { TestDisplayName = "A key too many" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","k":[5,1]}
                """)
            { TestDisplayName = "Text key is a number" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","k":["a","one"]}
                """)
            { TestDisplayName = "Number key is text" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","k":["a",null]}
                """)
            { TestDisplayName = "A key is null" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","s":"Name","k":["a",1]}
                """)
            { TestDisplayName = "Repeated name" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"\uD800","k":["a",1]}
                """)
            { TestDisplayName = "Half a surrogate pair in the sort" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","k":["\uD800",1]}
                """)
            { TestDisplayName = "Half a surrogate pair in a key" });

            Add(new TheoryDataRow<string>(
                """
                {"s":"Name","k":["a\u0000",1]}
                """)
            { TestDisplayName = "NUL in a key" });
        }
    }

    private enum Shade
    {
        Light,
        DarkBlue,
    }
}
