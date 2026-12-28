using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class SortBindingTests
{
    [Fact]
    public void Bind_SortableFields_AreReadInOrderUnderTheirPublishedNames()
    {
        var actual = SortBinding.Bind(Query("-CREATEDAT,name"), typeof(Item));

        Assert.Equal("-createdAt,name", actual?.ToString());
    }

    [Fact]
    public void Bind_FieldNotMarkedSortable_IsRefused()
    {
        var actual = Assert.Throws<InvalidSortException>(() => SortBinding.Bind(Query("secret"), typeof(Item)));

        Assert.Equal("'sort' cannot be applied: it does not name a field this collection sorts by.", actual.Message);
    }

    [Fact]
    public void Bind_FieldNamedTwice_IsRefused()
    {
        var actual = Assert.Throws<InvalidSortException>(() => SortBinding.Bind(Query("name,-Name"), typeof(Item)));

        Assert.Equal("'sort' cannot be applied: 'name' is named more than once.", actual.Message);
    }

    [Theory]
    [InlineData(",")]
    [InlineData(" , ")]
    public void Bind_NoField_IsRefused(string sort)
    {
        var actual = Assert.Throws<InvalidSortException>(() => SortBinding.Bind(Query(sort), typeof(Item)));

        Assert.Equal("'sort' cannot be applied: it names no field.", actual.Message);
    }

    private static QueryCollection Query(string sort) =>
        new(new Dictionary<string, StringValues> { [Sort.Parameter] = sort });

    [Sortable(nameof(CreatedAt), Default = true)]
    private sealed record Item : Resource
    {
        [Sortable]
        public string? Name { get; init; }

        public string? Secret { get; init; }
    }
}
