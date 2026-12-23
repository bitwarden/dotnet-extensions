using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Bitwarden.Server.Sdk.Resources.OpenApi;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class SchemaNamesTests
{
    [Theory]
    [InlineData(typeof(ResourceDocument<Gadget>), "GadgetDocument")]
    [InlineData(typeof(ResourceListDocument<Gadget>), "GadgetListDocument")]
    [InlineData(typeof(PagedResourceListDocument<Gadget>), "GadgetPagedListDocument")]
    [InlineData(typeof(CursorPagedResourceListDocument<Gadget>), "GadgetCursorListDocument")]
    [InlineData(typeof(BulkCreatedDocument<Gadget>), "GadgetBulkCreatedDocument")]
    public void For_Document_IsNamedAfterItsResource(Type type, string expected)
    {
        Assert.Equal(expected, SchemaNames.For(Info(type)));
    }

    [Theory]
    [InlineData(typeof(Page))]
    [InlineData(typeof(Sort))]
    [InlineData(typeof(PageNumber))]
    [InlineData(typeof(PageNumber?))]
    [InlineData(typeof(PageSize))]
    [InlineData(typeof(PageSize?))]
    [InlineData(typeof(PageAfter))]
    [InlineData(typeof(PageAfter?))]
    [InlineData(typeof(Fields<Gadget>))]
    [InlineData(typeof(Fields<Gadget>?))]
    [InlineData(typeof(Filter<Guid>))]
    [InlineData(typeof(Range<DateTimeOffset>))]
    public void For_QueryBoundType_HasNoSchemaOfItsOwn(Type type)
    {
        Assert.Null(SchemaNames.For(Info(type)));
    }

    [Theory]
    [InlineData(typeof(Shade))]
    [InlineData(typeof(Shade?))]
    public void For_Enumeration_IsInlined(Type type)
    {
        Assert.Null(SchemaNames.For(Info(type)));
    }

    [Theory]
    [InlineData(typeof(Gadget), "Gadget")]
    [InlineData(typeof(Box<Gadget>), "BoxOfGadget")]
    public void For_AnythingElse_KeepsTheGeneratorsName(Type type, string expected)
    {
        Assert.Equal(expected, SchemaNames.For(Info(type)));
    }

    private static JsonTypeInfo Info(Type type) =>
        JsonSerializerOptions.Web.GetTypeInfo(type);

    public sealed record Gadget : Resource;

    public enum Shade
    {
        Red,
    }

    public sealed class Box<T>
    {
        public T? Content { get; init; }
    }
}
