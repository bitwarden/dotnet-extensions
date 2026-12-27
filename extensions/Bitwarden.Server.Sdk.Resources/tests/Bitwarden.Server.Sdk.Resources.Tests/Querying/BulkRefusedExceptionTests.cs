using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class BulkRefusedExceptionTests
{
    [Fact]
    public void Message_SaysNothingWasChanged()
    {
        Assert.Contains("nothing was changed", new BulkRefusedException([]).Message, StringComparison.Ordinal);
    }
}
