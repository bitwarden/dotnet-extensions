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

    [Theory]
    [InlineData(true, 200)]
    [InlineData(false, 204)]
    public void SuccessStatus_WithAndWithoutAValue_OkOrNoContent(bool returnsValue, int expected)
    {
        Assert.Equal(expected, new StandardActionAttribute("mark").SuccessStatus(returnsValue));
    }
}
