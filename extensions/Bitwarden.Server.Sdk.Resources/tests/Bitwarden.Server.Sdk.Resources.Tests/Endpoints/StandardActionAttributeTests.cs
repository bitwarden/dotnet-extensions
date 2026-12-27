namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardActionAttributeTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Action_Blank_Refused(string action)
    {
        var actual = Assert.ThrowsAny<ArgumentException>(() => new StandardActionAttribute(action));

        Assert.Equal("action", actual.ParamName);
    }
}
