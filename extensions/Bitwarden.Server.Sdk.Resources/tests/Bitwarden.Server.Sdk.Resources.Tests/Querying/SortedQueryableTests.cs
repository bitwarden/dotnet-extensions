using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// A query ordered by a sort's fields in order of precedence, each in its own direction, with an
/// optional unique field last to break ties; and a field with nowhere to go is a wiring error.
/// </summary>
public sealed class SortedQueryableTests
{
    private static IQueryable<Row> Rows =>
        new[]
        {
            new Row { Id = 1, Name = "b", Count = 1 },
            new Row { Id = 2, Name = "a", Count = 2 },
            new Row { Id = 3, Name = "b", Count = 3 },
            new Row { Id = 4, Name = "a", Count = 2 },
        }.AsQueryable();

    [Theory]
    [InlineData("name", "count", new[] { 2, 4, 1, 3 })]
    [InlineData("name", "-count", new[] { 2, 4, 3, 1 })]
    [InlineData("-name", "count", new[] { 1, 3, 2, 4 })]
    [InlineData("-name", "-count", new[] { 3, 1, 2, 4 })]
    public void SortedBy_TwoFields_FirstTakesPrecedenceEachInItsDirection(string first, string second, int[] expected)
    {
        var actual = Rows.SortedBy(Sort.By(Parse(first), Parse(second))).ThenBy(row => row.Id).Select(row => row.Id);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SortedBy_TieBreak_OrdersRowsSharingEveryValue()
    {
        var actual = Rows.SortedBy(Sort.By(SortBy.Descending("count")), row => row.Id).Select(row => row.Id);

        Assert.Equal([3, 2, 4, 1], actual);
    }

    [Fact]
    public void SortedBy_SortForAResource_FieldTheResourceDoesNotSortBy_Throws()
    {
        var sort = Sort.For(typeof(Item), [SortBy.Ascending("count")]);

        var actual = Assert.Throws<InvalidOperationException>(() => Rows.SortedBy(sort));

        Assert.Equal("'count' is not a sortable field of the resource this sort was made for.", actual.Message);
    }

    [Fact]
    public void SortedBy_SortWithNoFields_Throws()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => Rows.SortedBy(Sort.For(typeof(Item), [])));

        Assert.Equal("A sort must order by at least one field.", actual.Message);
    }

    [Fact]
    public void SortedBy_SortBuiltByHand_PropertyTheEntityDoesNotHave_Throws()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => Rows.SortedBy(Sort.By(SortBy.Ascending("nope"))));

        Assert.Equal("'Row' has no property 'nope' to sort by. A sort built by hand names the entity's own properties.", actual.Message);
    }

    [Fact]
    public void SortedBy_NoSourceSortOrTieBreak_Throws()
    {
        var sort = Sort.By(SortBy.Ascending("name"));

        var noSource = Assert.Throws<ArgumentNullException>(() => ((IQueryable<Row>)null!).SortedBy(sort));

        Assert.Equal("source", noSource.ParamName);

        var noSort = Assert.Throws<ArgumentNullException>(() => Rows.SortedBy(null!));

        Assert.Equal("sort", noSort.ParamName);

        var noTieBreak = Assert.Throws<ArgumentNullException>(() => Rows.SortedBy<Row, int>(sort, null!));

        Assert.Equal("tieBreak", noTieBreak.ParamName);
    }

    private static SortBy Parse(string field) =>
        field.StartsWith('-') ? SortBy.Descending(field[1..]) : SortBy.Ascending(field);

    private sealed class Row
    {
        public int Id { get; init; }

        public string Name { get; init; } = "";

        public int Count { get; init; }

        public DateTimeOffset CreatedAt { get; init; }
    }

    [Sortable(nameof(CreatedAt), Default = true)]
    private sealed record Item : Resource
    {
        [Sortable]
        public string? Name { get; init; }
    }
}
