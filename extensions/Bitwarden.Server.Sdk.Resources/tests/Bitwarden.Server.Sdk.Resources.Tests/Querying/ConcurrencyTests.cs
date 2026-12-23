
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// The version check every update makes: a version sent must be the one stored, and no version
/// sent means the caller did not ask for the check.
/// </summary>
public sealed class ConcurrencyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("3")]
    public void Require_NoVersionOrTheStoredOne_Passes(string? sent)
    {
        Concurrency.Require(sent, 3);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("03")]
    [InlineData("")]
    public void Require_AnotherVersion_Conflicts(string sent)
    {
        var actual = Assert.Throws<ConflictException>(() => Concurrency.Require(sent, 3));

        Assert.Equal("The resource has changed since it was last read. Read it again and retry.", actual.Message);
    }
}
