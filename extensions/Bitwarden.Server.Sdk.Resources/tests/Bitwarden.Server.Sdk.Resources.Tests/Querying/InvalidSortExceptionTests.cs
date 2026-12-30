using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class InvalidSortExceptionTests
{
    [Fact]
    public void Errors_OfferTheSortableFields()
    {
        var refused = new InvalidSortException("nope", "it does not name a field this collection sorts by", ["createdAt", "name"]);

        var actual = Assert.Single(refused.Errors);

        Assert.Equal("422", actual.Status);
        Assert.Equal(ErrorCodes.InvalidValue, actual.Code);
        Assert.Equal(ErrorTitles.InvalidValue, actual.Title);
        Assert.Equal("sort", actual.Source!.Parameter);
        Assert.Equal(
            "'nope' cannot be used to sort: it does not name a field this collection sorts by. Sortable fields are 'createdAt', 'name'.",
            actual.Detail);
        Assert.Equal("'sort' cannot be applied: it does not name a field this collection sorts by.", refused.Message);
    }

    [Fact]
    public void Errors_NothingSortable_SayTheCollectionCannotBeSorted()
    {
        var actual = Assert.Single(new InvalidSortException("name", "nothing is sortable", []).Errors);

        Assert.Equal("'name' cannot be used to sort: nothing is sortable. This collection cannot be sorted.", actual.Detail);
    }
}
