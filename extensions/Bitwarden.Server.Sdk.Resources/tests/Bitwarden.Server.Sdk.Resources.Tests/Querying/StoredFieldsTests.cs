using System.Text.Json;
using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class StoredFieldsTests
{
    private static readonly Guid First = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private static IQueryable<Row> Rows =>
        new[] { new Row { OwnerId = Second, Name = "b" }, new Row { OwnerId = First, Name = "a" } }.AsQueryable();

    // Published as "owner", stored as OwnerId: the sort goes through MappedTo.
    [Fact]
    public void SortedBy_FieldMappedToAnotherProperty_SortsByThatProperty()
    {
        var actual = Rows.SortedBy(Sort.For(typeof(Mapped), [SortBy.Ascending("owner")])).Select(row => row.OwnerId);

        Assert.Equal([First, Second], actual);
    }

    [Fact]
    public void SortedBy_FieldNamedLikeItsProperty_SortsByIt()
    {
        var rows = new[] { new Row { OwnerId = First, Name = "b" }, new Row { OwnerId = Second, Name = "a" } }.AsQueryable();

        var actual = rows.SortedBy(Sort.For(typeof(Mapped), [SortBy.Ascending("name")])).Select(row => row.Name);

        Assert.Equal(["a", "b"], actual);
    }

    // The failure this exists for, caught on the first sort, with every missing field named at once.
    [Fact]
    public void SortedBy_SortableFieldWithNowhereToGo_FailsNamingIt()
    {
        var actual = Assert.Throws<InvalidOperationException>(() =>
            Rows.SortedBy(Sort.For(typeof(Unmapped), [SortBy.Ascending("name")])).ToList());

        Assert.Equal("'Unmapped' declares sortable fields that 'Row' has no property for: 'owner' (looked for 'Row.Owner'). Where a field is stored under another name, say so on the resource: [Sortable(MappedTo = nameof(Row.ThePropertyName))].", actual.Message);
    }

    [Fact]
    public void Matching_FieldMappedToAnotherProperty_FiltersByThatProperty()
    {
        var query = Query($$"""{ "==": [{ "var": "owner" }, "{{First}}"] }""");
        query.Resource = typeof(Mapped);

        var actual = Rows.Matching(query).Select(row => row.Name);

        Assert.Equal(["a"], actual);
    }

    [Fact]
    public void FilterableOf_PropertiesAndInheritedFields_AreThePublishedNamesAndWhereEachIsStored()
    {
        var actual = StoredFields.FilterableOf(typeof(Mapped));

        Assert.Equal(nameof(Row.OwnerId), actual["owner"]);
        Assert.Equal(nameof(Resource.CreatedAt), actual["createdAt"]);
        Assert.Equal(2, actual.Count);
    }

    [Theory]
    [ClassData(typeof(DeclarationsThatCannotMeanAnything))]
    public void FilterableOf_DeclarationThatCannotMeanAnything_Throws(Type resource, string expected)
    {
        var actual = Assert.Throws<InvalidOperationException>(() => StoredFields.FilterableOf(resource));

        Assert.Equal(expected, actual.Message);
    }

    public sealed class DeclarationsThatCannotMeanAnything : TheoryData<Type, string>
    {
        public DeclarationsThatCannotMeanAnything()
        {
            Add(new TheoryDataRow<Type, string>(
                typeof(PropertyNamingAField),
                "'PropertyNamingAField.Name' is marked [Filterable(\"name\")]. A property marks itself filterable; only the resource may name a field.")
            { TestDisplayName = "A property naming a field" });
            Add(new TheoryDataRow<Type, string>(
                typeof(ResourceNamingNoField),
                "'ResourceNamingNoField' is marked [Filterable] without naming one of its properties. On a resource the attribute names an inherited property, as in [Filterable(nameof(CreatedAt))].")
            { TestDisplayName = "A resource naming no field" });
            Add(new TheoryDataRow<Type, string>(
                typeof(ResourceNamingNoSuchProperty),
                "'ResourceNamingNoSuchProperty' is marked [Filterable] without naming one of its properties. On a resource the attribute names an inherited property, as in [Filterable(nameof(CreatedAt))].")
            { TestDisplayName = "A resource naming a property it does not have" });
            Add(new TheoryDataRow<Type, string>(
                typeof(FilterableTwice),
                "'FilterableTwice' declares 'name' filterable more than once.")
            { TestDisplayName = "A field declared filterable twice" });
        }
    }

    [Fact]
    public void FilterableOn_FieldWithNowhereToGo_FailsNamingIt()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => StoredFields.FilterableOn(typeof(FilterableUnmapped), typeof(Row)));

        Assert.Equal("'FilterableUnmapped' declares filterable fields that 'Row' has no property for: 'label' (looked for 'Row.Label'). Where a field is stored under another name, say so on the resource: [Filterable(MappedTo = nameof(Row.ThePropertyName))].", actual.Message);
    }

    [Fact]
    public void FilterableOf_PropertyTheSerializerIgnores_Throws()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => StoredFields.FilterableOf(typeof(FilterableIgnored)));

        Assert.Equal("'FilterableIgnored' declares 'Name' filterable, but [JsonIgnore] keeps it out of the resource.", actual.Message);
    }

    [Fact]
    public void FilterableOn_FieldStoredAsACollection_Throws()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => StoredFields.FilterableOn(typeof(Tagged), typeof(Row)));

        Assert.Equal("'Tagged' declares 'tags' filterable, but 'Row' stores it as a collection.", actual.Message);
    }

    [Fact]
    public void SortableOn_FieldStoredAsACollection_Throws()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => StoredFields.SortableOn(typeof(Tagged), typeof(Row)));

        Assert.Equal("'Tagged' declares 'tags' sortable, but 'Row' stores it as a collection.", actual.Message);
    }

    private static Query Query(string filter) => JsonSerializer.Deserialize<Query>(filter)!;

    private sealed class Row
    {
        public Guid OwnerId { get; set; }

        public string Name { get; set; } = "";

        public DateTimeOffset CreatedAt { get; set; }

        public List<string> Tags { get; set; } = [];
    }

    [Sortable(nameof(CreatedAt), Default = true)]
    [Filterable(nameof(CreatedAt))]
    private sealed record Mapped : Resource
    {
        [Sortable(MappedTo = nameof(Row.OwnerId))]
        [Filterable(MappedTo = nameof(Row.OwnerId))]
        public Guid Owner { get; init; }

        [Sortable]
        public string? Name { get; init; }
    }

    [Sortable(nameof(CreatedAt), Default = true)]
    private sealed record Unmapped : Resource
    {
        [Sortable]
        public Guid Owner { get; init; }

        [Sortable]
        public string? Name { get; init; }
    }

    private sealed record PropertyNamingAField : Resource
    {
        [Filterable("name")]
        public string? Name { get; init; }
    }

    [Filterable]
    private sealed record ResourceNamingNoField : Resource;

    [Filterable("Nope")]
    private sealed record ResourceNamingNoSuchProperty : Resource;

    [Filterable(nameof(Name))]
    private sealed record FilterableTwice : Resource
    {
        [Filterable]
        public string? Name { get; init; }
    }

    private sealed record FilterableUnmapped : Resource
    {
        [Filterable]
        public string? Label { get; init; }
    }

    private sealed record FilterableIgnored : Resource
    {
        [Filterable]
        [JsonIgnore]
        public string? Name { get; init; }
    }

    private sealed record Tagged : Resource
    {
        [Filterable]
        [Sortable(Default = true)]
        public List<string>? Tags { get; init; }
    }
}
