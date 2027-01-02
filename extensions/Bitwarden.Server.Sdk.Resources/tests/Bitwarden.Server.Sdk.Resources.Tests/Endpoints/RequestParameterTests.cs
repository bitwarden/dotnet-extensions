using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Endpoints;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class RequestParameterTests
{
    private static readonly MethodInfo Method =
        typeof(RequestParameterTests).GetMethod(nameof(Handler), BindingFlags.NonPublic | BindingFlags.Static)!;

    [Theory]
    [InlineData(0, typeof(int))]
    [InlineData(1, typeof(int))]
    [InlineData(2, typeof(string))]
    public void Underlying_NullableUnwrapped(int index, Type expected)
    {
        var actual = Of(Method.GetParameters()[index], "x");

        Assert.Equal(expected, actual.Underlying);
    }

    [Fact]
    public void DisplayName_ParameterWithoutAName_IsTheModelName()
    {
        Assert.Equal("value", Of(Method.ReturnParameter, "value").DisplayName);
    }

    [Fact]
    public void Validators_RequiredDeclaredAfterAnotherRule_First()
    {
        var actual = Of(Method.GetParameters()[4], "code").Validators;

        Assert.Equal([typeof(RequiredAttribute), typeof(MinLengthAttribute)], actual.Select(validator => validator.GetType()));
    }

    private static RequestParameter Of(ParameterInfo info, string modelName) =>
        new(0, info, ParameterKind.Simple, modelName, ValuePlace.Query, Required: false);

    private static int Handler(
        int count,
        int? limit,
        string? name,
        [Range(1, 10)][Display(Name = "Page size")] int size,
        [MinLength(3)][Required] string code) =>
        count + (limit ?? 0) + (name?.Length ?? 0) + size + code.Length;
}
