using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class SortableFieldsTests
{
    [Fact]
    public void Of_Declared_AreAlphabeticalUnderTheirPublishedNames()
    {
        var actual = SortableFields.Of(typeof(Item));

        Assert.Equal(["createdAt", "display_name", "owner"], actual.Select(field => field.Name));
    }

    [Fact]
    public void Of_Declared_CarryDirectionDefaultAndWhereEachIsStored()
    {
        var actual = SortableFields.Of(typeof(Item)).ToDictionary(field => field.Name);

        Assert.True(actual["createdAt"].Default);
        Assert.Equal(SortDirection.Descending, actual["createdAt"].Direction);
        Assert.Equal(nameof(Item.CreatedAt), actual["createdAt"].Stored);
        Assert.Equal("OwnerId", actual["owner"].Stored);
        Assert.Equal(SortDirection.Ascending, actual["owner"].Direction);
        Assert.Equal(nameof(Item.Label), actual["display_name"].Property.Name);
    }

    [Fact]
    public void Of_IsReadOncePerResource()
    {
        Assert.Same(SortableFields.Of(typeof(Item)), SortableFields.Of(typeof(Item)));
    }

    [Fact]
    public void Of_NothingDeclared_IsEmpty()
    {
        Assert.Empty(SortableFields.Of(typeof(Unsorted)));
    }

    [Theory]
    [InlineData(typeof(PagedResourceListDocument<Item>))]
    [InlineData(typeof(CursorPagedResourceListDocument<Item>))]
    [InlineData(typeof(ResourceListDocument<Item>))]
    [InlineData(typeof(ResourceDocument<Item>))]
    [InlineData(typeof(Task<PagedResourceListDocument<Item>>))]
    [InlineData(typeof(ValueTask<ResourceListDocument<Item>>))]
    [InlineData(typeof(ActionResult<ResourceListDocument<Item>>))]
    [InlineData(typeof(Task<ActionResult<ResourceListDocument<Item>>>))]
    public void ResourceOf_ADocument_IsItsResource(Type returnType)
    {
        Assert.Equal(typeof(Item), SortableFields.ResourceOf(returnType));
    }

    [Theory]
    [InlineData(typeof(void))]
    [InlineData(typeof(Item))]
    [InlineData(typeof(Task))]
    [InlineData(typeof(Task<int>))]
    [InlineData(typeof(List<Item>))]
    [InlineData(typeof(Task<List<Item>>))]
    public void ResourceOf_AnythingElse_IsNull(Type returnType)
    {
        Assert.Null(SortableFields.ResourceOf(returnType));
    }

    [Theory]
    [ClassData(typeof(DeclarationsThatCannotMeanAnything))]
    public void Of_DeclarationThatCannotMeanAnything_Throws(Type resource, string expected)
    {
        var actual = Assert.Throws<InvalidOperationException>(() => SortableFields.Of(resource));

        Assert.Equal(expected, actual.Message);
    }

    public sealed class DeclarationsThatCannotMeanAnything : TheoryData<Type, string>
    {
        public DeclarationsThatCannotMeanAnything()
        {
            Add(new TheoryDataRow<Type, string>(
                typeof(PropertyNamingAField),
                "'PropertyNamingAField.Name' is marked [Sortable(\"name\")]. A property marks itself sortable; only the resource may name a field.")
            { TestDisplayName = "A property naming a field" });
            Add(new TheoryDataRow<Type, string>(
                typeof(ResourceNamingNoField),
                "'ResourceNamingNoField' is marked [Sortable] without naming a field. On a resource the attribute names an inherited property, as in [Sortable(nameof(CreatedAt))].")
            { TestDisplayName = "A resource naming no field" });
            Add(new TheoryDataRow<Type, string>(
                typeof(ResourceNamingNoSuchProperty),
                "'ResourceNamingNoSuchProperty' is marked [Sortable(\"Nope\")], but has no such property.")
            { TestDisplayName = "A resource naming a property it does not have" });
            Add(new TheoryDataRow<Type, string>(
                typeof(DeclaredTwice),
                "'DeclaredTwice' declares 'name' sortable more than once.")
            { TestDisplayName = "A field declared sortable twice" });
            Add(new TheoryDataRow<Type, string>(
                typeof(DeclaredInTwoCases),
                "'DeclaredInTwoCases' declares 'name' sortable more than once.")
            { TestDisplayName = "Two fields whose names differ only in case" });
            Add(new TheoryDataRow<Type, string>(
                typeof(NoDefault),
                "'NoDefault' marks 0 of its sortable fields [Sortable(Default = true)]; exactly one must be. A collection is returned in some order whether the caller chose it or not, and a page is only meaningful against an order the caller knows.")
            { TestDisplayName = "No default sort" });
            Add(new TheoryDataRow<Type, string>(
                typeof(TwoDefaults),
                "'TwoDefaults' marks 2 of its sortable fields [Sortable(Default = true)]; exactly one must be. A collection is returned in some order whether the caller chose it or not, and a page is only meaningful against an order the caller knows.")
            { TestDisplayName = "Two default sorts" });
            Add(new TheoryDataRow<Type, string>(
                typeof(IgnoredField),
                "'IgnoredField' declares 'Name' sortable, but [JsonIgnore] keeps it out of the resource.")
            { TestDisplayName = "A property the serializer ignores" });
            Add(new TheoryDataRow<Type, string>(
                typeof(NamingAnIgnoredField),
                "'NamingAnIgnoredField' declares 'Name' sortable, but [JsonIgnore] keeps it out of the resource.")
            { TestDisplayName = "A resource naming a property the serializer ignores" });
        }
    }

    [Sortable(nameof(CreatedAt), Default = true, Descending = true)]
    private sealed record Item : Resource
    {
        [Sortable(MappedTo = "OwnerId")]
        public string? Owner { get; init; }

        [Sortable]
        [JsonPropertyName("display_name")]
        public string? Label { get; init; }

        public string? Unsortable { get; init; }
    }

    private sealed record Unsorted : Resource
    {
        public string? Name { get; init; }
    }

    private sealed record PropertyNamingAField : Resource
    {
        [Sortable("name", Default = true)]
        public string? Name { get; init; }
    }

    [Sortable]
    private sealed record ResourceNamingNoField : Resource
    {
        [Sortable(Default = true)]
        public string? Name { get; init; }
    }

    [Sortable("Nope")]
    private sealed record ResourceNamingNoSuchProperty : Resource
    {
        [Sortable(Default = true)]
        public string? Name { get; init; }
    }

    [Sortable(nameof(Name))]
    private sealed record DeclaredTwice : Resource
    {
        [Sortable(Default = true)]
        public string? Name { get; init; }
    }

    private sealed record DeclaredInTwoCases : Resource
    {
        [Sortable(Default = true)]
        public string? Name { get; init; }

        [Sortable]
        [JsonPropertyName("NAME")]
        public string? Label { get; init; }
    }

    private sealed record IgnoredField : Resource
    {
        [Sortable(Default = true)]
        [JsonIgnore]
        public string? Name { get; init; }
    }

    [Sortable(nameof(Name), Default = true)]
    private sealed record NamingAnIgnoredField : Resource
    {
        [JsonIgnore]
        public string? Name { get; init; }
    }

    private sealed record NoDefault : Resource
    {
        [Sortable]
        public string? Name { get; init; }
    }

    private sealed record TwoDefaults : Resource
    {
        [Sortable(Default = true)]
        public string? Name { get; init; }

        [Sortable(Default = true)]
        public string? Label { get; init; }
    }
}
