namespace Bitwarden.Server.Sdk.Authorization.Tests;

public sealed class ContextRequirementsTests
{
    [Fact]
    public void Options_AreTheAttributeItCarries()
    {
        var options = new AuthorizationAttribute { Scope = "vault.read", Settled = true };

        Assert.Same(options, new ContextRequirements(options).Options);
    }

    [Fact]
    public void Equality_FollowsWhatTheOptionsDemand()
    {
        var read = new ContextRequirements(new AuthorizationAttribute { Scope = "vault.read" });

        Assert.Equal(read, new ContextRequirements(new AuthorizationAttribute { Scope = "vault.read" }));
        Assert.NotEqual(read, new ContextRequirements(new AuthorizationAttribute { Scope = "vault.write" }));
    }
}
