using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class FieldsBindingTests
{
    [Fact]
    public void Bind_Absent_IsEveryAttribute()
    {
        var actual = (Fields<Widget>)FieldsBinding.Bind(typeof(Fields<Widget>), new QueryCollection());

        Assert.Null(actual.Names);
        Assert.True(actual.Includes("name"));
    }

    [Fact]
    public void Bind_CommaSeparated_IsThoseAttributes_TrimmedAndWithoutEmpties()
    {
        var actual = (Fields<Widget>)FieldsBinding.Bind(typeof(Fields<Widget>), Query(" name , ,notes"));

        Assert.Equal(["name", "notes"], actual.Names!.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Bind_AnotherCase_IsThePublishedName()
    {
        var actual = (Fields<Widget>)FieldsBinding.Bind(typeof(Fields<Widget>), Query("NAME"));

        Assert.Equal(["name"], actual.Names!);
        Assert.True(actual.Includes("name"));
    }

    [Fact]
    public void Bind_SentTwice_TakesTheLast()
    {
        var actual = (Fields<Widget>)FieldsBinding.Bind(typeof(Fields<Widget>), Query("name", "notes"));

        Assert.Equal(["notes"], actual.Names!);
    }

    [Fact]
    public void Attributes_IgnoredProperties_AreOnlyThoseSometimesWritten()
    {
        Assert.Contains("nick", Fields<Ignoring>.Attributes);
        Assert.DoesNotContain("hidden", Fields<Ignoring>.Attributes);
        Assert.DoesNotContain("unwritten", Fields<Ignoring>.Attributes);
    }

    // Sent but empty asks for no attributes, which is not the same as not asking.
    [Fact]
    public void Bind_Empty_IsNoAttributes()
    {
        var actual = (Fields<Widget>)FieldsBinding.Bind(typeof(Fields<Widget>), Query(string.Empty));

        Assert.Empty(actual.Names!);
        Assert.False(actual.Includes("name"));
    }

    // Unwrapped from the reflection that built it, so the caller gets a 422 rather than a 500.
    [Fact]
    public void Bind_UnknownAttribute_IsRefusedAsItself()
    {
        var actual = Assert.Throws<InvalidFieldsException>(() => FieldsBinding.Bind(typeof(Fields<Widget>), Query("name,nope")));

        Assert.Equal(
            "The 'fields[widget]' parameter names something that is not one of the resource's attributes.", actual.Message);
        Assert.Equal(
            "The 'fields[widget]' parameter names 'nope', which is not one of the resource's attributes.",
            Assert.Single(actual.Errors).Detail);
    }

    private static QueryCollection Query(params string[] values) =>
        new(new Dictionary<string, StringValues> { [Fields<Widget>.Parameter] = values });

    public sealed record Ignoring : Resource
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Nick { get; init; }

        [JsonIgnore]
        public string? Hidden { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
        public string? Unwritten { get; init; }
    }

    public sealed record Widget : Resource
    {
        public string? Name { get; init; }

        public string? Notes { get; init; }
    }
}
