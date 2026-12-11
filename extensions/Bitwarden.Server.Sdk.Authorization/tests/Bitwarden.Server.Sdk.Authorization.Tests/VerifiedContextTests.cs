using Bitwarden.Server.Sdk.Context;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// A call's context as its context token says: a call straight from the service that asserted or delegated it
/// unless the token's actor chain says otherwise.
/// </summary>
public sealed class VerifiedContextTests
{
    private static readonly Guid Organization = new("0c000000-0000-4000-8000-00000000000c");
    private static readonly Guid User = new("a1000000-0000-4000-8000-00000000000a");

    private static VerifiedContext Verified(int hops = 1) =>
        new(Organization, User, null, new ContextValue(), "a-context-token", ContextToken.Delegated, hops);

    [Fact]
    public void Hops_DefaultsToOne()
    {
        var verified = new VerifiedContext(
            Organization, User, null, new ContextValue(), "a-context-token", ContextToken.Asserted);

        Assert.Equal(1, verified.Hops);
    }

    [Fact]
    public void Equality_IsByValue()
    {
        Assert.Equal(Verified(), Verified());
        Assert.NotEqual(Verified(), Verified(hops: 2));
        Assert.NotEqual(Verified(), Verified() with { Mode = ContextToken.Asserted });
    }

    [Theory]
    [InlineData("delegated")]
    [InlineData("")]
    [InlineData("SIGNED")]
    public void New_AModeThatIsNeitherDelegatedNorAsserted_Refused(string mode)
    {
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VerifiedContext(Organization, User, null, new ContextValue(), "a-context-token", mode));

        Assert.Equal("Mode", refusal.ParamName);
        Assert.Equal(mode, refusal.ActualValue);
        Assert.StartsWith("A verified context's mode is DELEGATED or ASSERTED.", refusal.Message);
    }

    [Fact]
    public void With_AModeThatIsNeitherDelegatedNorAsserted_Refused()
    {
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => Verified() with { Mode = "delegated" });

        Assert.Equal("Mode", refusal.ParamName);
        Assert.Equal("delegated", refusal.ActualValue);
        Assert.StartsWith("A verified context's mode is DELEGATED or ASSERTED.", refusal.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void New_FewerThanOneHop_Refused(int hops)
    {
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => Verified(hops));

        Assert.Equal("Hops", refusal.ParamName);
        Assert.Equal(hops, refusal.ActualValue);
        Assert.StartsWith(
            "A verified context passed through at least one service, so its hops are 1 or more.", refusal.Message);
    }

    [Fact]
    public void With_FewerThanOneHop_Refused()
    {
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => Verified() with { Hops = 0 });

        Assert.Equal("Hops", refusal.ParamName);
        Assert.Equal(0, refusal.ActualValue);
        Assert.StartsWith(
            "A verified context passed through at least one service, so its hops are 1 or more.", refusal.Message);
    }

    [Fact]
    public void ToString_LeavesTheTokenOut()
    {
        var text = Verified().ToString();

        Assert.DoesNotContain("a-context-token", text);
        Assert.Equal(
            $"VerifiedContext {{ Organization = {Organization}, User = {User}, Provider = , Context = {new ContextValue()}, "
            + $"Mode = {ContextToken.Delegated}, Hops = 1 }}",
            text);
    }
}
