using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.OpenApi;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class DefaultStringLengthSchemaTransformerTests
{
    [Fact]
    public async Task TransformAsync_FreeFormString_GetsTheDefaultLength()
    {
        var schema = Schema(("name", new OpenApiSchema { Type = JsonSchemaType.String }));

        await Transform(schema, typeof(Gadget));

        Assert.Equal(255, Property(schema, "name").MaxLength);
    }

    [Fact]
    public async Task TransformAsync_NullableString_GetsTheDefaultLength()
    {
        var schema = Schema(("note", new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null }));

        await Transform(schema, typeof(Gadget));

        Assert.Equal(255, Property(schema, "note").MaxLength);
    }

    [Fact]
    public async Task TransformAsync_EncryptedMemberOfANonResource_GetsItsDeclaredBoundAndNothingElseChanges()
    {
        var schema = Schema(
            ("reason", new OpenApiSchema { Type = JsonSchemaType.String }),
            ("key", new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null }));

        await Transform(schema, typeof(Decision));

        Assert.Equal(40, Property(schema, "key").MaxLength);
        Assert.Null(Property(schema, "reason").MaxLength);
    }

    [Fact]
    public async Task TransformAsync_EncryptedMember_GetsItsDeclaredBound()
    {
        var schema = Schema(("secret", new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null }));

        await Transform(schema, typeof(Gadget));

        Assert.Equal(50, Property(schema, "secret").MaxLength);
    }

    [Theory]
    [InlineData("name", 255)]
    [InlineData("link", 255)]
    [InlineData("contents", 255)]
    [InlineData("range", 255)]
    [InlineData("shortRange", 9)]
    [InlineData("code", 10)]
    [InlineData("long", 4000)]
    [InlineData("unlimited", null)]
    [InlineData("secret", 60)]
    [InlineData("inherited", 70)]
    [InlineData("overridden", 80)]
    public async Task TransformAsync_ResourcesString_GetsTheLimitValidationEnforces(string member, int? expected)
    {
        var schema = Schema((member, new OpenApiSchema { Type = JsonSchemaType.String }));

        await Transform(schema, typeof(Positional));

        Assert.Equal(expected, Property(schema, member).MaxLength);
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(300, 255)]
    public async Task TransformAsync_AlreadyBounded_KeepsTheSmaller(int published, int expected)
    {
        var schema = Schema(("name", new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = published }));

        await Transform(schema, typeof(Gadget));

        Assert.Equal(expected, Property(schema, "name").MaxLength);
    }

    [Fact]
    public async Task TransformAsync_MembersThatAreNotStrings_GetNoLength()
    {
        var schema = Schema(
            ("createdAt", new OpenApiSchema { Type = JsonSchemaType.String, Format = "date-time" }),
            ("kind", new OpenApiSchema { Type = JsonSchemaType.String, Enum = [JsonValue.Create("SMALL")] }),
            ("count", new OpenApiSchema { Type = JsonSchemaType.Integer }));

        await Transform(schema, typeof(Gadget));

        Assert.Null(Property(schema, "createdAt").MaxLength);
        Assert.Null(Property(schema, "kind").MaxLength);
        Assert.Null(Property(schema, "count").MaxLength);
    }

    [Fact]
    public async Task TransformAsync_MemberNotInTheSchema_IsSkipped()
    {
        var schema = Schema(("other", new OpenApiSchema { Type = JsonSchemaType.String }));

        await Transform(schema, typeof(Gadget));

        Assert.Equal(["other"], schema.Properties!.Keys);
        Assert.Null(Property(schema, "other").MaxLength);
    }

    [Fact]
    public async Task TransformAsync_IdAndType_GetNoLength()
    {
        var schema = Schema(
            ("id", new OpenApiSchema { Type = JsonSchemaType.String }),
            ("type", new OpenApiSchema { Type = JsonSchemaType.String }));

        await Transform(schema, typeof(Gadget));

        Assert.Null(Property(schema, "id").MaxLength);
        Assert.Null(Property(schema, "type").MaxLength);
    }

    [Fact]
    public async Task TransformAsync_ReferencedMember_IsLeftAlone()
    {
        var schema = Schema();
        schema.Properties!["name"] = new OpenApiSchemaReference("Name", new OpenApiDocument());

        await Transform(schema, typeof(Gadget));

        Assert.IsType<OpenApiSchemaReference>(schema.Properties["name"]);
    }

    [Fact]
    public async Task TransformAsync_NotAResource_IsLeftAlone()
    {
        var schema = Schema(("reason", new OpenApiSchema { Type = JsonSchemaType.String }));

        await Transform(schema, typeof(Arguments));

        Assert.Null(Property(schema, "reason").MaxLength);
    }

    [Fact]
    public async Task TransformAsync_ResourceWithoutProperties_IsLeftAlone()
    {
        var schema = new OpenApiSchema();

        await Transform(schema, typeof(Gadget));

        Assert.Null(schema.Properties);
    }

    private static OpenApiSchema Schema(params (string Name, OpenApiSchema Schema)[] properties) => new()
    {
        Type = JsonSchemaType.Object,
        Properties = properties.ToDictionary(property => property.Name, IOpenApiSchema (property) => property.Schema),
    };

    private static OpenApiSchema Property(OpenApiSchema schema, string name) => (OpenApiSchema)schema.Properties![name];

    private static Task Transform(OpenApiSchema schema, Type type) =>
        new DefaultStringLengthSchemaTransformer().TransformAsync(schema, new OpenApiSchemaTransformerContext
        {
            DocumentName = "v1",
            JsonTypeInfo = JsonSerializerOptions.Web.GetTypeInfo(type),
            JsonPropertyInfo = null,
            ParameterDescription = null,
            ApplicationServices = new ServiceCollection().BuildServiceProvider(),
        }, TestContext.Current.CancellationToken);

    public sealed record Gadget : Resource
    {
        public string Name { get; init; } = null!;

        public string? Note { get; init; }

        [Encrypted(50)]
        public string? Secret { get; init; }

        public Kind Kind { get; init; }

        public int Count { get; init; }
    }

    public enum Kind
    {
        Small,
    }

    public abstract record PositionalBase(string? Inherited) : Resource
    {
        [StringLength(80)]
        public virtual string? Overridden { get; init; }
    }

    public sealed record Positional(
        string Name,
        [Url] string Link,
        [Base64String] string Contents,
        [Length(1, 300)] string Range,
        [Length(1, 9)] string ShortRange,
        [StringLength(10)] string Code,
        [MaxLength(4000)] string Long,
        [MaxLength] string Unlimited,
        [Encrypted(60)] string Secret,
        [StringLength(70)] string? Inherited) : PositionalBase(Inherited)
    {
        public override string? Overridden { get; init; }
    }

    public sealed class Arguments
    {
        public string? Reason { get; init; }
    }

    public sealed class Decision
    {
        public string? Reason { get; init; }

        [Encrypted(40)]
        public string? Key { get; init; }
    }
}
