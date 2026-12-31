using Bitwarden.Server.Sdk.Resources.OpenApi;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class FilteringDocumentTransformerTests
{
    [Theory]
    [InlineData(nameof(Handlers.ByGuid), JsonSchemaType.String, "uuid")]
    [InlineData(nameof(Handlers.ByDate), JsonSchemaType.String, "date-time")]
    [InlineData(nameof(Handlers.ByLocalDate), JsonSchemaType.String, "date-time")]
    [InlineData(nameof(Handlers.ByFlag), JsonSchemaType.Boolean, null)]
    [InlineData(nameof(Handlers.ByCount), JsonSchemaType.Integer, "int32")]
    [InlineData(nameof(Handlers.ByTotal), JsonSchemaType.Integer, "int64")]
    [InlineData(nameof(Handlers.ByDay), JsonSchemaType.String, "date")]
    [InlineData(nameof(Handlers.ByLevel), JsonSchemaType.Integer, null)]
    [InlineData(nameof(Handlers.ByAmount), JsonSchemaType.Number, null)]
    [InlineData(nameof(Handlers.ByRatio), JsonSchemaType.Number, null)]
    [InlineData(nameof(Handlers.ByName), JsonSchemaType.String, null)]
    public async Task TransformAsync_Filter_IsPublishedAsItsElement(string handler, JsonSchemaType type, string? format)
    {
        var operation = await Transform(handler, new OpenApiParameter { Name = "value", Description = "Only these.", Required = true });

        var filter = Assert.Single(operation.Parameters!);
        Assert.Equal("filter[value]", filter.Name);
        Assert.Equal(ParameterLocation.Query, filter.In);
        Assert.True(filter.Required);
        Assert.Equal("Only these.", filter.Description);
        Assert.Equal(type, filter.Schema!.Type);
        Assert.Equal(format, filter.Schema.Format);
    }

    [Fact]
    public async Task TransformAsync_EnumFilter_ListsTheWireValues()
    {
        var operation = await Transform(nameof(Handlers.ByShade), new OpenApiParameter { Name = "value" });

        var filter = Assert.Single(operation.Parameters!);
        Assert.Equal(JsonSchemaType.String, filter.Schema!.Type);
        Assert.Equal(["DEEP_RED", "AMBER"], filter.Schema.Enum!.Select(value => value!.GetValue<string>()));
    }

    [Theory]
    [InlineData("Only these.", "Only these. May be repeated, comma-delimited, or both.")]
    [InlineData(null, "May be repeated, comma-delimited, or both.")]
    public async Task TransformAsync_ListFilter_IsAnArraySayingCommasWork(string? authored, string expected)
    {
        var operation = await Transform(nameof(Handlers.ByGuids), new OpenApiParameter { Name = "value", Description = authored });

        var filter = Assert.Single(operation.Parameters!);
        Assert.Equal(JsonSchemaType.Array, filter.Schema!.Type);
        Assert.Equal("uuid", filter.Schema.Items!.Format);
        Assert.Equal(expected, filter.Description);
    }

    [Theory]
    [InlineData(nameof(Handlers.WithinDates), "a date-time", ", so [2000-01-01T00:00:00Z,2001-01-01T00:00:00Z) is the year 2000")]
    [InlineData(nameof(Handlers.WithinDays), "a date", ", so [2000-01-01,2001-01-01) is the year 2000")]
    [InlineData(nameof(Handlers.WithinCounts), "an integer", ", so [3,10) is 3 or more and less than 10")]
    [InlineData(nameof(Handlers.WithinAmounts), "a number", ", so [3,10) is 3 or more and less than 10")]
    [InlineData(nameof(Handlers.WithinIds), "a UUID", "")]
    [InlineData(nameof(Handlers.WithinFlags), "a boolean", "")]
    public async Task TransformAsync_RangeFilter_IsAPatternedStringNamingItsBounds(string handler, string bound, string example)
    {
        var operation = await Transform(handler, new OpenApiParameter { Name = "value" });

        var filter = Assert.Single(operation.Parameters!);
        Assert.Equal("filter[value]", filter.Name);
        Assert.Equal(JsonSchemaType.String, filter.Schema!.Type);
        Assert.Equal(@"^[\[(].+,.+[\])]$", filter.Schema.Pattern);
        Assert.Equal(
            "A range: [ or ( to include or exclude the lower bound, then the two bounds separated by a comma, then ] or ) for the "
            + $"upper. Each bound is {bound}, or * for no limit{example}.",
            filter.Description);
    }

    [Fact]
    public async Task TransformAsync_RangeFilter_KeepsTheAuthorsDescriptionFirst()
    {
        var operation = await Transform(nameof(Handlers.WithinDates), new OpenApiParameter { Name = "value", Description = "Created within." });

        Assert.StartsWith("Created within. A range: ", Assert.Single(operation.Parameters!).Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransformAsync_OtherParameters_AreLeftAlone()
    {
        var page = new OpenApiParameter { Name = "page[number]" };

        var operation = await Transform(nameof(Handlers.ByGuid), page, new OpenApiParameter { Name = "value" });

        Assert.Same(page, operation.Parameters![0]);
        Assert.Equal("filter[value]", operation.Parameters[1].Name);
    }

    [Fact]
    public async Task TransformAsync_NoFilters_IsLeftAlone()
    {
        var value = new OpenApiParameter { Name = "value" };

        var operation = await Transform(nameof(Handlers.Plain), value);

        Assert.Same(value, Assert.Single(operation.Parameters!));
    }

    [Fact]
    public async Task TransformAsync_NoParameters_IsLeftAlone()
    {
        var operation = await Transform(nameof(Handlers.ByGuid));
        operation.Parameters = null;

        await Run(OpenApiDocuments.With(operation), nameof(Handlers.ByGuid));

        Assert.Null(operation.Parameters);
    }

    [Fact]
    public async Task TransformAsync_OperationNotInTheDocument_IsSkipped()
    {
        var operation = new OpenApiOperation { Parameters = [new OpenApiParameter { Name = "value" }] };

        await Run(OpenApiDocuments.With(operation), nameof(Handlers.ByGuid), "api/v1/elsewhere");

        Assert.Equal("value", Assert.Single(operation.Parameters).Name);
    }

    [Fact]
    public async Task TransformAsync_NoPaths_IsLeftAlone()
    {
        var document = new OpenApiDocument { Paths = null! };

        await Run(document, nameof(Handlers.ByGuid));

        Assert.Null(document.Paths);
    }

    private static async Task<OpenApiOperation> Transform(string handler, params OpenApiParameter[] parameters)
    {
        var operation = new OpenApiOperation { Parameters = [.. parameters] };
        await Run(OpenApiDocuments.With(operation), handler);
        return operation;
    }

    private static Task Run(OpenApiDocument document, string handler, string path = OpenApiDocuments.Path) =>
        OpenApiDocuments.Transform(
            new FilteringDocumentTransformer(),
            document,
            OpenApiDocuments.Describe(typeof(Handlers).GetMethod(handler)!, path: path));

    public enum Shade
    {
        DeepRed,
        Amber,
    }

    public static class Handlers
    {
        public static void ByGuid(Filter<Guid>? value)
        {
        }

        public static void ByGuids(Filter<List<Guid>>? value)
        {
        }

        public static void ByDate(Filter<DateTimeOffset>? value)
        {
        }

        public static void ByLocalDate(Filter<DateTime>? value)
        {
        }

        public static void ByFlag(Filter<bool>? value)
        {
        }

        public static void ByCount(Filter<int>? value)
        {
        }

        public static void ByTotal(Filter<long>? value)
        {
        }

        public static void ByDay(Filter<DateOnly>? value)
        {
        }

        public static void ByLevel(Filter<short>? value)
        {
        }

        public static void ByAmount(Filter<decimal>? value)
        {
        }

        public static void ByRatio(Filter<double>? value)
        {
        }

        public static void ByName(Filter<string>? value)
        {
        }

        public static void ByShade(Filter<Shade>? value)
        {
        }

        public static void WithinDates(Filter<Range<DateTimeOffset>>? value)
        {
        }

        public static void WithinDays(Filter<Range<DateOnly>>? value)
        {
        }

        public static void WithinAmounts(Filter<Range<decimal>>? value)
        {
        }

        public static void WithinIds(Filter<Range<Guid>>? value)
        {
        }

        public static void WithinCounts(Filter<Range<int>>? value)
        {
        }

        public static void WithinFlags(Filter<Range<bool>>? value)
        {
        }

        public static void Plain(string? value)
        {
        }
    }
}
