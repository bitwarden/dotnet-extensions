using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardOperationShapeTests
{
    [Theory]
    [InlineData(typeof(void))]
    [InlineData(typeof(Task))]
    [InlineData(typeof(ValueTask))]
    [InlineData(typeof(IActionResult))]
    [InlineData(typeof(OkResult))]
    [InlineData(typeof(Task<IActionResult>))]
    public void UnwrapReturnType_NoValue_Nothing(Type returnType)
    {
        Assert.Null(StandardOperationShape.UnwrapReturnType(returnType));
    }

    [Theory]
    [InlineData(typeof(ResourceDocument<Shaped>))]
    [InlineData(typeof(Task<ResourceDocument<Shaped>>))]
    [InlineData(typeof(ValueTask<ResourceDocument<Shaped>>))]
    [InlineData(typeof(ActionResult<ResourceDocument<Shaped>>))]
    [InlineData(typeof(Task<ActionResult<ResourceDocument<Shaped>>>))]
    public void UnwrapReturnType_Wrapped_TheTypeOnTheWire(Type returnType)
    {
        Assert.Equal(typeof(ResourceDocument<Shaped>), StandardOperationShape.UnwrapReturnType(returnType));
    }

    [Fact]
    public void UnwrapReturnType_OtherGeneric_Kept()
    {
        Assert.Equal(typeof(List<string>), StandardOperationShape.UnwrapReturnType(typeof(List<string>)));
    }

    [Theory]
    [InlineData("api/v1/users", "")]
    [InlineData("api/v2/users", "V2")]
    [InlineData("v3", "V3")]
    [InlineData("api/v12/users/{id}", "V12")]
    [InlineData("api/users", "")]
    [InlineData("api/v2beta/users", "")]
    [InlineData("api/xv2/users", "")]
    public void OperationIdSuffix_Route_FirstVersionUnmarked(string route, string expected)
    {
        Assert.Equal(expected, StandardOperationShape.OperationIdSuffix(route));
    }

    [Fact]
    public void OperationIdSuffix_NoRoute_Empty()
    {
        Assert.Equal(string.Empty, StandardOperationShape.OperationIdSuffix(null));
    }

    [Theory]
    [InlineData("CreateUser", "createUser")]
    [InlineData("createUser", "createUser")]
    [InlineData("X", "x")]
    [InlineData("", "")]
    public void CamelCase_Name_FirstLetterLowered(string name, string expected)
    {
        Assert.Equal(expected, StandardOperationShape.CamelCase(name));
    }

    public sealed record Shaped : Resource;
}
