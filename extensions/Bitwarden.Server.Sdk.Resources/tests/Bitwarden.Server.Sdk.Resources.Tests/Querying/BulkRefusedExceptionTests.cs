using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// An all-or-nothing bulk operation refused, carrying every item's error so the caller can fix
/// them all in one go, and saying nothing was changed.
/// </summary>
public sealed class BulkRefusedExceptionTests
{
    [Fact]
    public void Message_SaysNothingWasChanged()
    {
        Assert.Contains("nothing was changed", new BulkRefusedException([]).Message, StringComparison.Ordinal);
    }
}
