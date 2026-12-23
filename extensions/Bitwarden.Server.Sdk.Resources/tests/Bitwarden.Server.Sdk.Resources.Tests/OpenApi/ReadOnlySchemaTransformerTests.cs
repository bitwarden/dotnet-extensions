using System.Text.Json;
using Bitwarden.Server.Sdk.Resources.OpenApi;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class ReadOnlySchemaTransformerTests
{
    [Fact]
    public async Task TransformAsync_ReadOnlyMembers_AreNamedAndNotChanged()
    {
        var member = new OpenApiSchema();
        var schema = new OpenApiSchema { Properties = new Dictionary<string, IOpenApiSchema> { ["serialNumber"] = member } };

        await Transform(schema, typeof(Gadget));

        var marker = Assert.IsType<JsonNodeExtension>(schema.Extensions![ReadOnlySchemaTransformer.Marker]);
        Assert.Equal(["overridden", "serialNumber"], marker.Node.AsArray().Select(name => name!.GetValue<string>()).Order());
        Assert.False(member.ReadOnly);
    }

    [Fact]
    public async Task TransformAsync_NoReadOnlyMembers_IsNotMarked()
    {
        var schema = new OpenApiSchema();

        await Transform(schema, typeof(Plain));

        Assert.Null(schema.Extensions);
    }

    private static Task Transform(OpenApiSchema schema, Type type) =>
        new ReadOnlySchemaTransformer().TransformAsync(schema, new OpenApiSchemaTransformerContext
        {
            DocumentName = "v1",
            JsonTypeInfo = JsonSerializerOptions.Web.GetTypeInfo(type),
            JsonPropertyInfo = null,
            ParameterDescription = null,
            ApplicationServices = new ServiceCollection().BuildServiceProvider(),
        }, TestContext.Current.CancellationToken);

    public class Base
    {
        [ReadOnly]
        public virtual string? Overridden { get; init; }
    }

    public sealed class Gadget : Base
    {
        [ReadOnly]
        public string? SerialNumber { get; init; }

        public string? Label { get; init; }

        public override string? Overridden { get; init; }
    }

    public sealed class Plain
    {
        public string? Label { get; init; }
    }
}
