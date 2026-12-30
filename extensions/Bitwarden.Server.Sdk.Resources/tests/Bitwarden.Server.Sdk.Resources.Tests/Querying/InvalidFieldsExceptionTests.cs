using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class InvalidFieldsExceptionTests
{
    [Fact]
    public void Errors_AreOne422AtTheParameter_NamingTheAttribute()
    {
        var refused = new InvalidFieldsException("nope");

        var actual = Assert.Single(refused.Errors);

        Assert.Equal("422", actual.Status);
        Assert.Equal(ErrorCodes.InvalidValue, actual.Code);
        Assert.Equal(ErrorTitles.InvalidValue, actual.Title);
        Assert.Equal("fields", actual.Source!.Parameter);
        Assert.Equal("The 'fields' parameter names 'nope', which is not one of the resource's attributes.", actual.Detail);
    }

    [Fact]
    public void Message_LeavesOutTheAttribute()
    {
        var refused = new InvalidFieldsException("nope");

        Assert.Equal("The 'fields' parameter names something that is not one of the resource's attributes.", refused.Message);
    }
}
