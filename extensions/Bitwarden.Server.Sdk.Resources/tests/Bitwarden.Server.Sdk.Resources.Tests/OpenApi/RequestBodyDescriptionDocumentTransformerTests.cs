using Bitwarden.Server.Sdk.Resources.OpenApi;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class RequestBodyDescriptionDocumentTransformerTests
{
    private const string Collection = "api/v1/gizmos";

    [Theory]
    [InlineData(nameof(Handlers.CreateGizmo), "The gizmo to create.")]
    [InlineData(nameof(Handlers.ReplaceGizmo), "What the gizmo should become. An attribute left unset is cleared, not kept.")]
    [InlineData(nameof(Handlers.CreateGizmos), "The gizmo resources to create, each as a single create takes it.")]
    [InlineData(nameof(Handlers.ReplaceGizmos), "The gizmo resources to replace, each carrying its identifier. An attribute left unset is cleared, not kept.")]
    [InlineData(nameof(Handlers.UpdateGizmos), "The fields to change, and which gizmo resources to change, named by 'ids'. A field left out is left alone.")]
    [InlineData(nameof(Handlers.DeleteGizmos), "Which gizmo resources to delete, described by 'filter'.")]
    [InlineData(nameof(Handlers.Purge), "Which gizmo resources to purge, named by 'ids' or described by 'filter'.")]
    [InlineData(nameof(Handlers.Move), "Which gizmo resources to move, named by 'ids' or described by 'filter', and what the action is given for them.")]
    [InlineData(nameof(Handlers.SearchGizmos), "The filter selecting which gizmo resources to return.")]
    public async Task TransformAsync_StandardOperation_DescribesItsBody(string handler, string expected)
    {
        var body = await Transform(handler, payload: null);

        Assert.Equal(expected, body.Description);
    }

    [Fact]
    public async Task TransformAsync_Action_LiftsThePayloadsSummary()
    {
        var body = await Transform(nameof(Handlers.Archive), payload: "What archiving is given.");

        Assert.Equal("What archiving is given.", body.Description);
    }

    [Fact]
    public async Task TransformAsync_ActionWithoutASummary_NamesTheAction()
    {
        var body = await Transform(nameof(Handlers.Archive), payload: " ");

        Assert.Equal("Arguments for the archive action.", body.Description);
    }

    [Theory]
    [InlineData("The body's own summary.", "The body's own summary.")]
    [InlineData(null, "The request body.")]
    public async Task TransformAsync_PlainBodyBeforeACancellationToken_TakesTheBodysSummary(string? payload, string expected)
    {
        var body = await Transform(nameof(Handlers.Note), payload);

        Assert.Equal(expected, body.Description);
    }

    // .NET paired the author's comment with this body correctly, so it is left alone.
    [Fact]
    public async Task TransformAsync_PlainBodyLast_KeepsTheAuthorsComment()
    {
        var body = await Transform(nameof(Handlers.NoteLast), payload: "The body's own summary.");

        Assert.Equal("Cancels the request.", body.Description);
    }

    [Fact]
    public async Task TransformAsync_BulkBodyUnderAnotherStandard_KeepsTheAuthorsComment()
    {
        var body = await Transform(nameof(Handlers.Mislabeled), payload: null);

        Assert.Equal("Cancels the request.", body.Description);
    }

    [Fact]
    public async Task TransformAsync_NoBody_IsSkipped()
    {
        var operation = new OpenApiOperation();

        await Run(OpenApiDocuments.With(operation, HttpMethod.Post), nameof(Handlers.CreateGizmo));

        Assert.Null(operation.RequestBody);
    }

    [Fact]
    public async Task TransformAsync_OperationNotInTheDocument_IsSkipped()
    {
        var operation = Operation(payload: null);

        await Run(OpenApiDocuments.With(operation, HttpMethod.Post), nameof(Handlers.CreateGizmo), "api/v1/elsewhere");

        Assert.Equal("Cancels the request.", operation.RequestBody!.Description);
    }

    [Fact]
    public async Task TransformAsync_NoPaths_IsLeftAlone()
    {
        var document = new OpenApiDocument { Paths = null! };

        await Run(document, nameof(Handlers.CreateGizmo));

        Assert.Null(document.Paths);
    }

    private static async Task<IOpenApiRequestBody> Transform(string handler, string? payload)
    {
        var operation = Operation(payload);
        await Run(OpenApiDocuments.With(operation, HttpMethod.Post), handler);
        return operation.RequestBody!;
    }

    // As .NET leaves it: the body described with the cancellation token's comment.
    private static OpenApiOperation Operation(string? payload) => new()
    {
        RequestBody = new OpenApiRequestBody
        {
            Description = "Cancels the request.",
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["application/json"] = new() { Schema = new OpenApiSchema { Description = payload } },
            },
        },
    };

    private static Task Run(OpenApiDocument document, string handler, string path = OpenApiDocuments.Path) =>
        OpenApiDocuments.Transform(
            new RequestBodyDescriptionDocumentTransformer(),
            document,
            OpenApiDocuments.Describe(typeof(Handlers).GetMethod(handler)!, HttpMethod.Post, path: path));

    public sealed record Gizmo : Resource;

    public sealed record Arguments
    {
        public string? Reason { get; init; }
    }

    public static class Handlers
    {
        [StandardCreate]
        public static void CreateGizmo(ResourceDocument<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardUpdate]
        public static void ReplaceGizmo(string id, ResourceDocument<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardBulkCreate(Collection)]
        public static void CreateGizmos(BulkCreate<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardBulkReplace(Collection)]
        public static void ReplaceGizmos(BulkReplace<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardBulkUpdate(Collection, Targeting = Targeting.Ids)]
        public static void UpdateGizmos(BulkUpdate<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardBulkDelete(Collection, Targeting = Targeting.Filter)]
        public static void DeleteGizmos(BulkDelete<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardBulkAction(Collection)]
        public static void Purge(BulkAction<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardBulkAction(Collection)]
        public static void Move(BulkAction<Gizmo, Arguments> request, CancellationToken cancellationToken)
        {
        }

        [StandardSearch(Collection)]
        public static void SearchGizmos(Search<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardReadOne]
        public static void Mislabeled(BulkCreate<Gizmo> request, CancellationToken cancellationToken)
        {
        }

        [StandardAction]
        public static void Archive(string id, Arguments request, CancellationToken cancellationToken)
        {
        }

        public static void Note([FromBody] Arguments request, CancellationToken cancellationToken)
        {
        }

        public static void NoteLast(CancellationToken cancellationToken, [FromBody] Arguments request)
        {
        }
    }
}
