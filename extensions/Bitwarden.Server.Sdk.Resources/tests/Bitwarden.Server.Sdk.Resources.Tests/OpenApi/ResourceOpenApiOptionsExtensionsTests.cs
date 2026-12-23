using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class ResourceOpenApiOptionsExtensionsTests
{
    [Fact]
    public async Task DescribeResources_Resource_IsEnvelopedAndNoMarkerIsLeft()
    {
        var document = await Generate(app => app.MapGet("api/v1/gears/{id}", GearsEndpoints.ReadGear).WithStandards());

        Assert.Equal(
            ["Error", "ErrorResponse", "ErrorSource", "Gear", "GearAttributes", "GearDocument"],
            Schemas(document).Select(schema => schema.Key).Order(StringComparer.Ordinal));
        Assert.Equal("#/components/schemas/Gear", (string?)Schemas(document)["GearDocument"]!["properties"]!["data"]!["$ref"]);
        Assert.Equal(["id", "type", "attributes"], Members(document, "Gear"));
        Assert.Equal(["gear"], Schemas(document)["Gear"]!["properties"]!["type"]!["enum"]!.AsArray().Select(value => (string?)value));
        Assert.Contains("teeth", Members(document, "GearAttributes"));
        Assert.Equal(255, (int?)Schemas(document)["GearAttributes"]!["properties"]!["teeth"]!["maxLength"]);
        Assert.True((bool?)Schemas(document)["GearAttributes"]!["properties"]!["createdAt"]!["readOnly"]);
        Assert.DoesNotContain("x-bitwarden", document.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DescribeResources_ReadWithFields_IsTheFieldsParameterAlone()
    {
        var document = await Generate(app => app.MapGet("api/v1/gears/{id}", GearsEndpoints.ReadGear).WithStandards());

        var parameters = Operation(document, "/api/v1/gears/{id}", "get")["parameters"]!.AsArray();
        Assert.Equal(["id", "fields"], parameters.Select(parameter => (string?)parameter!["name"]));
        Assert.Equal("string", (string?)parameters[1]!["schema"]!["type"]);
    }

    [Fact]
    public async Task DescribeResources_PagedLists_ShareTheirPagingMetadata()
    {
        var document = await Generate(app =>
        {
            app.MapGet("api/v1/gears", GearsEndpoints.ListGears).WithStandards();
            app.MapGet("api/v1/gear-events", GearsEndpoints.ListGearEvents).WithStandards();
        });

        Assert.Equal("#/components/schemas/PageMeta", (string?)Schemas(document)["GearPagedListDocument"]!["properties"]!["meta"]!["$ref"]);
        Assert.Equal("#/components/schemas/CursorPageMeta", (string?)Schemas(document)["GearCursorListDocument"]!["properties"]!["meta"]!["$ref"]);
        Assert.Equal(["pageCount", "pageNumber", "pageSize", "totalCount"], Members(document, "PageMeta"));
        Assert.Equal(["pageSize", "hasMore", "cursor"], Members(document, "CursorPageMeta"));

        var parameters = Operation(document, "/api/v1/gears", "get")["parameters"]!.AsArray();
        Assert.Equal(["page[number]", "page[size]", "filter[teeth]", "sort"], parameters.Select(parameter => (string?)parameter!["name"]));
        Assert.Equal(200, (int?)parameters[1]!["schema"]!["maximum"]);
        Assert.Contains("teeth", (string?)parameters[3]!["description"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task DescribeResources_BulkDelete_HasAtomicAndNoContent()
    {
        var document = await Generate(app => app.MapDelete("api/v1/gears", GearsEndpoints.DeleteGears).WithStandards());

        var operation = Operation(document, "/api/v1/gears", "delete");
        Assert.Equal(["atomic"], operation["parameters"]!.AsArray().Select(parameter => (string?)parameter!["name"]));
        Assert.Equal(["Gears and shapes"], operation["tags"]!.AsArray().Select(tag => (string?)tag));
        Assert.Equal(["204", "default"], operation["responses"]!.AsObject().Select(response => response.Key));
        Assert.Equal("Which gear resources to delete, named by 'ids' or described by 'filter'.", (string?)operation["requestBody"]!["description"]);
    }

    [Fact]
    public async Task DescribeResources_StandardHandlerReturningNothing_AnswersNoContent()
    {
        var document = await Generate(app =>
        {
            app.MapPost("api/v1/pings", GearsEndpoints.Ping).WithStandards();
            app.MapPost("api/v1/plain-pings", GearsEndpoints.Ping);
        });

        Assert.Equal(["204", "default"], Operation(document, "/api/v1/pings", "post")["responses"]!.AsObject().Select(response => response.Key));
        Assert.Equal(["200", "default"], Operation(document, "/api/v1/plain-pings", "post")["responses"]!.AsObject().Select(response => response.Key));
    }

    [Fact]
    public async Task DescribeResources_ResourceThatIsAMemberOfAnother_IsFlatThere()
    {
        var document = await Generate(app =>
        {
            app.MapGet("api/v1/gears/{id}", GearsEndpoints.ReadGear).WithStandards();
            app.MapGet("api/v1/gearboxes/{id}", GearsEndpoints.ReadGearbox).WithStandards();
        });

        var gearbox = Schemas(document)["GearboxAttributes"]!["properties"]!;
        Assert.Contains("\"#/components/schemas/FlatGear\"", gearbox["first"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("#/components/schemas/FlatGear", (string?)gearbox["rest"]!["items"]!["$ref"]);
        Assert.Contains("\"#/components/schemas/FlatGearbox\"", gearbox["spare"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(["id", "type", "attributes"], Members(document, "Gear"));
        Assert.Equal(["id", "teeth", "type"], Members(document, "FlatGear").Intersect(["id", "teeth", "type", "attributes"]).Order());
        Assert.Contains(
            "\"#/components/schemas/FlatGearbox\"",
            Schemas(document)["FlatGearbox"]!["properties"]!["spare"]!.ToJsonString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DescribeResources_PolymorphicResource_EachAlternativeIsAsItIsSent()
    {
        var document = await Generate(app =>
        {
            app.MapGet("api/v1/shapes/{id}", GearsEndpoints.ReadShape).WithStandards();
            app.MapGet("api/v1/drawings", GearsEndpoints.ReadDrawing);
        });

        Assert.Equal(["#/components/schemas/ShapeCircle", "#/components/schemas/ShapeSquare", "#/components/schemas/ShapeBase"], Alternatives("Shape"));
        Assert.Equal(["#/components/schemas/FlatShapeCircle", "#/components/schemas/FlatShapeSquare", "#/components/schemas/FlatShapeBase"], Alternatives("FlatShape"));
        Assert.Equal("#/components/schemas/FlatShape", (string?)Schemas(document)["Drawing"]!["properties"]!["shape"]!["$ref"]);
        Assert.Equal(["id", "type", "attributes"], Members(document, "ShapeCircle"));
        Assert.Equal(["id", "type", "attributes"], Members(document, "ShapeBase"));
        Assert.Contains("radius", Members(document, "ShapeCircleAttributes"));
        Assert.Contains("radius", Members(document, "FlatShapeCircle"));
        Assert.DoesNotContain("attributes", Members(document, "FlatShapeCircle"));

        IEnumerable<string?> Alternatives(string schema) =>
            Schemas(document)[schema]!["anyOf"]!.AsArray().Select(alternative => (string?)alternative!["$ref"]);
    }

    [Fact]
    public async Task DescribeResources_AbstractPolymorphicResource_DiscriminatedOnlyWhereFlat()
    {
        var document = await Generate(app =>
        {
            app.MapGet("api/v1/engines/{id}", GearsEndpoints.ReadEngine).WithStandards();
            app.MapGet("api/v1/workshops", GearsEndpoints.ReadWorkshop);
        });

        Assert.Null(Schemas(document)["Engine"]!["discriminator"]);
        Assert.Equal("fuel", (string?)Schemas(document)["FlatEngine"]!["discriminator"]!["propertyName"]);
        Assert.Equal("#/components/schemas/FlatEngineSteamEngine", (string?)Schemas(document)["FlatEngine"]!["discriminator"]!["mapping"]!["steam"]);
        Assert.True(Schemas(document).ContainsKey("FlatEngineSteamEngine"));
    }

    [Fact]
    public async Task DescribeResources_ResourceNoDocumentCarries_KeepsItsNameAndIsFlat()
    {
        var document = await Generate(app => app.MapGet("api/v1/crates", GearsEndpoints.ReadCrate));

        Assert.Contains("teeth", Members(document, "Gear"));
        Assert.Equal(["gear"], Schemas(document)["Gear"]!["properties"]!["type"]!["enum"]!.AsArray().Select(value => (string?)value));
        Assert.False(Schemas(document).ContainsKey("GearAttributes"));
        Assert.False(Schemas(document).ContainsKey("FlatGear"));
        Assert.DoesNotContain("x-bitwarden", document.ToJsonString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(IssuedFirst))]
    [InlineData(typeof(HomeFirst))]
    public async Task DescribeResources_TypeUsedReadOnlyAndNot_IsReadOnlyOnlyWhereMarked(Type letter)
    {
        var document = await Generate(app =>
        {
            if (letter == typeof(IssuedFirst))
            {
                app.MapPost("api/v1/letters", ([FromBody] IssuedFirst letter) => string.Empty);
            }
            else
            {
                app.MapPost("api/v1/letters", ([FromBody] HomeFirst letter) => string.Empty);
            }
        });

        var members = Schemas(document)[letter.Name]!["properties"]!;
        Assert.True((bool?)members["issued"]!["readOnly"]);
        Assert.Contains("\"#/components/schemas/Address\"", members["issued"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Null(members["home"]!["readOnly"]);
        Assert.True((bool?)members["stamp"]!["readOnly"]);
        Assert.Null(Schemas(document)["Address"]!["readOnly"]);
    }

    private static async Task<JsonObject> Generate(Action<WebApplication> map)
    {
        var document = await OpenApiDocuments.Generate(
            options => options.DescribeResources(),
            map,
            services =>
            {
                services.AddStandardEndpoints();
                services.AddSingleton(new AuthorizationDefaults { ReadScope = "gears.read", WriteScope = "gears.write" });
            });

        return JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1, TestContext.Current.CancellationToken))!
            .AsObject();
    }

    private static JsonObject Schemas(JsonObject document) => document["components"]!["schemas"]!.AsObject();

    private static IEnumerable<string> Members(JsonObject document, string schema) =>
        Schemas(document)[schema]!["properties"]!.AsObject().Select(member => member.Key);

    private static JsonObject Operation(JsonObject document, string path, string verb) => document["paths"]![path]![verb]!.AsObject();

    public sealed record Gear : Resource
    {
        [Filterable]
        [Sortable(Default = true)]
        public required string Teeth { get; init; }
    }

    public sealed record Gearbox : Resource
    {
        public Gear? First { get; init; }

        public required IReadOnlyList<Gear> Rest { get; init; }

        public Gearbox? Spare { get; init; }
    }

    public sealed class Crate
    {
        public required Gear Gear { get; init; }
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
    [JsonDerivedType(typeof(Circle), "circle")]
    [JsonDerivedType(typeof(Square), "square")]
    public record Shape : Resource;

    public sealed record Circle : Shape
    {
        public required int Radius { get; init; }
    }

    public sealed record Square : Shape
    {
        public required int Side { get; init; }
    }

    public sealed class Drawing
    {
        public required Shape Shape { get; init; }
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "fuel")]
    [JsonDerivedType(typeof(SteamEngine), "steam")]
    public abstract record Engine : Resource;

    public sealed record SteamEngine : Engine
    {
        public required int Pressure { get; init; }
    }

    public sealed class Workshop
    {
        public required Engine Engine { get; init; }
    }

    public sealed record Address(string Street);

    public sealed class IssuedFirst
    {
        [ReadOnly]
        public required Address Issued { get; init; }

        public required Address Home { get; init; }

        [ReadOnly]
        public string? Stamp { get; init; }
    }

    public sealed class HomeFirst
    {
        public required Address Home { get; init; }

        [ReadOnly]
        public required Address Issued { get; init; }

        [ReadOnly]
        public string? Stamp { get; init; }
    }

    [ApiTag("Gears and shapes")]
    public static class GearsEndpoints
    {
#pragma warning disable IDE0060
        [StandardReadOne]
        public static ResourceDocument<Gear> ReadGear(string id, Fields<Gear> fields) => null!;

        [StandardReadOne]
        public static ResourceDocument<Gearbox> ReadGearbox(string id) => null!;

        [StandardReadMany]
        public static PagedResourceListDocument<Gear> ListGears(PageNumber number, PageSize size, Filter<string>? teeth, Sort? sort) => null!;

        [StandardReadMany]
        public static CursorPagedResourceListDocument<Gear> ListGearEvents(PageSize size, PageAfter after) => null!;

        [StandardBulkDelete("api/v1/gears")]
        public static void DeleteGears(BulkDelete<Gear> request)
        {
        }

        public static void Ping()
        {
        }

        [StandardReadOne]
        public static ResourceDocument<Shape> ReadShape(string id) => null!;

        public static Drawing ReadDrawing() => null!;

        [StandardReadOne]
        public static ResourceDocument<Engine> ReadEngine(string id) => null!;

        public static Workshop ReadWorkshop() => null!;

        public static Crate ReadCrate() => null!;
#pragma warning restore IDE0060
    }
}
