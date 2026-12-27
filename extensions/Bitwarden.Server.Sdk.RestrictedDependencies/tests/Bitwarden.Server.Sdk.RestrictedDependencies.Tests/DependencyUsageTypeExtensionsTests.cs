namespace Bitwarden.Server.Sdk.RestrictedDependencies.Tests;

public class DependencyUsageTypeExtensionsTests
{
    [Fact]
    public void EveryKind_RoundTripsThroughItsToken()
    {
        Assert.All(Enum.GetValues<DependencyUsageType>(), kind =>
        {
            Assert.True(DependencyUsageTypeExtensions.TryParse(kind.ToToken(), out var parsed), $"'{kind}' has no token.");
            Assert.Equal(kind, parsed);
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("bogus")]
    [InlineData("Member")]
    [InlineData("member ")]
    public void TryParse_UnknownToken_ReturnsFalseRatherThanThrowing(string token)
    {
        Assert.False(DependencyUsageTypeExtensions.TryParse(token, out _));
    }
}
