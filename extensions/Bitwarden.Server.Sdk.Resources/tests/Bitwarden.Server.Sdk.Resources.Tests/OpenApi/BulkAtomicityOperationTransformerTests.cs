using System.Reflection;
using Bitwarden.Server.Sdk.Resources.OpenApi;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class BulkAtomicityOperationTransformerTests
{
    [Theory]
    [InlineData(nameof(Handlers.UpdateWidgets))]
    [InlineData(nameof(Handlers.DeleteWidgets))]
    [InlineData(nameof(Handlers.CreateWidgets))]
    [InlineData(nameof(Handlers.ReplaceWidgets))]
    [InlineData(nameof(Handlers.Archive))]
    public async Task TransformAsync_EveryBulkOperation_PublishesAtomic(string handler)
    {
        var operation = new OpenApiOperation();

        await Transform(operation, handler);

        var atomic = Assert.Single(operation.Parameters!);
        Assert.Equal("atomic", atomic.Name);
        Assert.Equal(ParameterLocation.Query, atomic.In);
        Assert.False(atomic.Required);
        Assert.Equal(JsonSchemaType.Boolean, atomic.Schema!.Type);
    }

    [Fact]
    public async Task TransformAsync_BothModes_DefaultsToAllOrNothing()
    {
        var operation = new OpenApiOperation();

        await Transform(operation, nameof(Handlers.UpdateWidgets));

        var atomic = Assert.Single(operation.Parameters!);
        Assert.True(atomic.Schema!.Default!.GetValue<bool>());
        Assert.Null(atomic.Schema.Enum);
        Assert.Equal(
            "Whether every resource must succeed for any to change. 'true' is all-or-nothing and the default; 'false' is "
            + "best-effort, where each resource succeeds or fails on its own.",
            atomic.Description);
    }

    [Fact]
    public async Task TransformAsync_AllOrNothingOnly_PermitsOnlyTrue()
    {
        var operation = new OpenApiOperation();

        await Transform(operation, nameof(Handlers.CreateWidgets));

        var atomic = Assert.Single(operation.Parameters!);
        Assert.True(atomic.Schema!.Default!.GetValue<bool>());
        Assert.True(Assert.Single(atomic.Schema.Enum!)!.GetValue<bool>());
        Assert.Equal(
            "All-or-nothing: no resource changes unless every resource succeeds. This operation supports no other mode, and "
            + "refuses 'false' with 422.",
            atomic.Description);
    }

    [Fact]
    public async Task TransformAsync_BestEffortOnly_PermitsOnlyFalse()
    {
        var operation = new OpenApiOperation();

        await Transform(operation, nameof(Handlers.DeleteWidgets));

        var atomic = Assert.Single(operation.Parameters!);
        Assert.False(atomic.Schema!.Default!.GetValue<bool>());
        Assert.False(Assert.Single(atomic.Schema.Enum!)!.GetValue<bool>());
        Assert.Equal(
            "Best-effort: each resource succeeds or fails on its own. This operation supports no other mode, and refuses 'true' "
            + "with 422.",
            atomic.Description);
    }

    [Fact]
    public async Task TransformAsync_DeclaredParameters_AreKept()
    {
        var operation = new OpenApiOperation { Parameters = [new OpenApiParameter { Name = "dryRun" }] };

        await Transform(operation, nameof(Handlers.ReplaceWidgets));

        Assert.Equal(["dryRun", "atomic"], operation.Parameters.Select(parameter => parameter.Name));
    }

    [Fact]
    public async Task TransformAsync_NotABulkOperation_GetsNothing()
    {
        var operation = new OpenApiOperation();

        await Transform(operation, nameof(Handlers.GetWidget));

        Assert.Null(operation.Parameters);
    }

    [Fact]
    public async Task TransformAsync_NoHandlerKnown_GetsNothing()
    {
        var operation = new OpenApiOperation();

        await Transform(operation, handler: null);

        Assert.Null(operation.Parameters);
    }

    [Fact]
    public async Task TransformAsync_NoOperationOrContext_Throws()
    {
        var transformer = new BulkAtomicityOperationTransformer();

        var noOperation = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            transformer.TransformAsync(null!, Context(handler: null), TestContext.Current.CancellationToken));

        Assert.Equal("operation", noOperation.ParamName);

        var noContext = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            transformer.TransformAsync(new OpenApiOperation(), null!, TestContext.Current.CancellationToken));

        Assert.Equal("context", noContext.ParamName);
    }

    private static Task Transform(OpenApiOperation operation, string? handler) =>
        new BulkAtomicityOperationTransformer().TransformAsync(
            operation,
            Context(handler is null ? null : typeof(Handlers).GetMethod(handler)),
            TestContext.Current.CancellationToken);

    private static OpenApiOperationTransformerContext Context(MethodInfo? handler) => new()
    {
        DocumentName = "v1",
        Description = new ApiDescription
        {
            ActionDescriptor = new ActionDescriptor { EndpointMetadata = handler is null ? [] : [handler] },
        },
        ApplicationServices = new ServiceCollection().BuildServiceProvider(),
    };

    public static class Handlers
    {
        private const string Collection = "api/v1/widgets";

        [StandardBulkUpdate(Collection, Supports = Atomicity.AllOrNothing | Atomicity.BestEffort)]
        public static void UpdateWidgets()
        {
        }

        [StandardBulkDelete(Collection, Supports = Atomicity.BestEffort)]
        public static void DeleteWidgets()
        {
        }

        [StandardBulkCreate(Collection)]
        public static void CreateWidgets()
        {
        }

        [StandardBulkReplace(Collection)]
        public static void ReplaceWidgets()
        {
        }

        [StandardBulkAction(Collection)]
        public static void Archive()
        {
        }

        [StandardReadOne]
        public static void GetWidget()
        {
        }
    }
}
