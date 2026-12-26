using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class QueryTermTests
{
    [Fact]
    public void New_HasNoOperatorFieldValueOrTerms()
    {
        var actual = new QueryTerm();

        Assert.Null(actual.Operator);
        Assert.Null(actual.Field);
        Assert.Null(actual.Value);
        Assert.NotNull(actual.Terms);
        Assert.Empty(actual.Terms);
    }
}
