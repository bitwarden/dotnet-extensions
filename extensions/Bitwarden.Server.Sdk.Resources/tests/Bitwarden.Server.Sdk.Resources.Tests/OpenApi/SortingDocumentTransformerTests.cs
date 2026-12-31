using Bitwarden.Server.Sdk.Resources.OpenApi;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class SortingDocumentTransformerTests
{
    [Fact]
    public async Task TransformAsync_Sort_NamesTheFieldsAndTheDefault()
    {
        var operation = await Transform(nameof(Handlers.ListRanked), new OpenApiParameter { Name = "sort", Required = false });

        var sort = Assert.Single(operation.Parameters!);
        Assert.Equal("sort", sort.Name);
        Assert.Equal(ParameterLocation.Query, sort.In);
        Assert.False(sort.Required);
        Assert.Equal(JsonSchemaType.String, sort.Schema!.Type);
        Assert.Equal("-rank", sort.Schema.Default!.GetValue<string>());
        Assert.Equal(
            "Comma-delimited, in order of precedence; prefix a field with `-` to sort it descending. "
            + "Sortable fields: `label`, `rank`. Defaults to `-rank`.",
            sort.Description);
    }

    [Fact]
    public async Task TransformAsync_AuthoredDescription_Leads()
    {
        var operation = await Transform(nameof(Handlers.ListRankedLater), new OpenApiParameter { Name = "order", Description = "The order to list in.  " });

        var sort = Assert.Single(operation.Parameters!);
        Assert.Equal("sort", sort.Name);
        Assert.StartsWith("The order to list in. Comma-delimited", sort.Description, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "This collection cannot be sorted.")]
    [InlineData("Ignored here.", "Ignored here.")]
    public async Task TransformAsync_NothingSortable_SaysSoUnlessTheAuthorDescribedIt(string? authored, string expected)
    {
        var operation = await Transform(nameof(Handlers.ListUnsorted), new OpenApiParameter { Name = "sort", Description = authored });

        var sort = Assert.Single(operation.Parameters!);
        Assert.Equal(expected, sort.Description);
        Assert.Null(sort.Schema!.Default);
    }

    [Fact]
    public async Task TransformAsync_HandlerNotReturningResources_HasNothingSortable()
    {
        var operation = await Transform(nameof(Handlers.ListNothing), new OpenApiParameter { Name = "sort" });

        Assert.Equal("This collection cannot be sorted.", Assert.Single(operation.Parameters!).Description);
    }

    [Fact]
    public async Task TransformAsync_OtherParameters_AreLeftAlone()
    {
        var page = new OpenApiParameter { Name = "page[size]" };

        var operation = await Transform(nameof(Handlers.ListRanked), page);

        Assert.Same(page, Assert.Single(operation.Parameters!));
    }

    [Fact]
    public async Task TransformAsync_NoSort_IsLeftAlone()
    {
        var sort = new OpenApiParameter { Name = "sort" };

        var operation = await Transform(nameof(Handlers.Plain), sort);

        Assert.Same(sort, Assert.Single(operation.Parameters!));
    }

    [Fact]
    public async Task TransformAsync_NoParametersOrPaths_IsLeftAlone()
    {
        var operation = new OpenApiOperation();

        await Run(OpenApiDocuments.With(operation), nameof(Handlers.ListRanked));
        await Run(new OpenApiDocument { Paths = null! }, nameof(Handlers.ListRanked));

        Assert.Null(operation.Parameters);
    }

    private static async Task<OpenApiOperation> Transform(string handler, params OpenApiParameter[] parameters)
    {
        var operation = new OpenApiOperation { Parameters = [.. parameters] };
        await Run(OpenApiDocuments.With(operation), handler);
        return operation;
    }

    private static Task Run(OpenApiDocument document, string handler) =>
        OpenApiDocuments.Transform(
            new SortingDocumentTransformer(),
            document,
            OpenApiDocuments.Describe(typeof(Handlers).GetMethod(handler)!));

    public sealed record Ranked : Resource
    {
        [Sortable]
        public string? Label { get; init; }

        [Sortable(Default = true, Descending = true)]
        public int Rank { get; init; }
    }

    public sealed record Unsorted : Resource;

    public static class Handlers
    {
        public static PagedResourceListDocument<Ranked> ListRanked(Sort? sort) => null!;

        public static Task<ResourceListDocument<Ranked>> ListRankedLater(Sort? order) => null!;

        public static ResourceListDocument<Unsorted> ListUnsorted(Sort? sort) => null!;

        public static void ListNothing(Sort? sort)
        {
        }

        public static ResourceListDocument<Ranked> Plain(string? sort) => null!;
    }
}
