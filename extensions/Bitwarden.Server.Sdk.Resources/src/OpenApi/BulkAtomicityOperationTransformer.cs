using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes the <c>atomic</c> parameter on every bulk operation, with the modes the operation supports and the
/// default.
/// </summary>
internal sealed class BulkAtomicityOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        if (Supported(context) is not { } supported)
        {
            return Task.CompletedTask;
        }

        var both = supported.HasFlag(Atomicity.AllOrNothing) && supported.HasFlag(Atomicity.BestEffort);
        var allOrNothing = supported.HasFlag(Atomicity.AllOrNothing);

        var schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Boolean,
            Default = JsonValue.Create(allOrNothing),
        };

        if (!both)
        {
            schema.Enum = [JsonValue.Create(allOrNothing)];
        }

        (operation.Parameters ??= []).Add(new OpenApiParameter
        {
            Name = BulkChecks.AtomicParameter,
            In = ParameterLocation.Query,
            Required = false,
            Description = both
                ? "Whether every resource must succeed for any to change. 'true' is "
                  + "all-or-nothing and the default; 'false' is best-effort, where each "
                  + "resource succeeds or fails on its own."
                : allOrNothing
                    ? "All-or-nothing: no resource changes unless every resource succeeds. This "
                      + "operation supports no other mode, and refuses 'false' with 422."
                    : "Best-effort: each resource succeeds or fails on its own. This operation "
                      + "supports no other mode, and refuses 'true' with 422.",
            Schema = schema,
        });

        return Task.CompletedTask;
    }

    /// <summary>
    /// The atomicity the operation offers, or null when it is not a bulk operation.
    /// </summary>
    private static Atomicity? Supported(OpenApiOperationTransformerContext context) =>
        OperationMethods.Of(context.Description.ActionDescriptor) is { } method
            ? method.GetCustomAttributes(inherit: true).OfType<IBulkOperation>().FirstOrDefault()?.Supports
            : null;
}
