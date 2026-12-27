using System.ComponentModel.DataAnnotations;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public sealed record ParityItem : Resource
{
    [StringLength(10)]
    [Sortable(Default = true)]
    public string Name { get; init; } = null!;

    public string? Note { get; init; }

    [Range(1, 100)]
    public int Quantity { get; init; }

    public ParityAddress? Address { get; init; }

    public List<ParityAddress>? Others { get; init; }

    [Encrypted(50)]
    public string? Secret { get; init; }
}

public sealed record ParityAddress
{
    public string City { get; init; } = null!;

    [StringLength(5)]
    public string? Zip { get; init; }
}

public static class Parity
{
    public const string Collection = "api/v1/parity-items";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var items = endpoints.MapGroup(Collection).WithStandards();
        items.MapPost("", CreateParityItem);
        items.MapGet("", ListParityItems);
        items.MapGet("required", ListRequiredParityItems);
        items.MapGet("by-guid/{id}", GetParityItemByGuid);
        items.MapGet("{id}", GetParityItem);
        items.MapPut("{id}", UpdateParityItem);
        items.MapPost("{id}/actions/submit", Submit);
        items.MapPost("{id}/actions/submit-optionally", SubmitOptionally);
        items.MapDelete("{id}", DeleteParityItem);
        items.MapPut("{id}/file", UploadFile);
        items.MapPost("form", ExchangeForm);
        items.MapGet("by-query", ListParityItemsByQuery);

        endpoints.MapPost($"{Collection}:bulk-delete", BulkDeleteParityItems).WithStandards();
    }

    [StandardCreate]
    public static ResourceDocument<ParityItem> CreateParityItem(ResourceDocument<ParityItem> request) =>
        StandardResponses.CreateResponse(request.Data with { Id = "created" });

    [StandardReadMany]
    public static PagedResourceListDocument<ParityItem> ListParityItems(
        Filter<Guid>? id,
        Filter<Range<DateTimeOffset>>? createdAt,
        Filter<List<string>>? tag,
        Sort? sort,
        [FromQuery] bool permanent = false,
        [FromQuery] Guid? grant = null,
        [FromQuery] DateTimeOffset? since = null,
        [FromHeader(Name = "X-Request-Email")] string? email = null,
        PageNumber pageNumber = default,
        PageSize pageSize = default)
    {
        var page = new Page { Number = pageNumber, Size = pageSize };

        return StandardResponses.ReadManyResponse(
            ParityAnswers.Three(ParityAnswers.Invariant(() =>
                $"{id?.Value} {createdAt?.Value} {string.Join('|', tag?.Value ?? [])} {sort} {permanent} {grant} {since:O} {email}")),
            page);
    }

    [StandardReadMany("required")]
    public static ResourceListDocument<ParityItem> ListRequiredParityItems(Filter<Guid> organizationId) =>
        StandardResponses.ReadManyResponse<ParityItem>([ParityAnswers.Item("one", organizationId.Value.ToString())]);

    [StandardReadOne("by-guid/{id}")]
    public static ResourceDocument<ParityItem> GetParityItemByGuid(Guid id) =>
        StandardResponses.ReadOneResponse(ParityAnswers.Item(id.ToString(), "by guid"));

    [StandardReadOne]
    public static ResourceDocument<ParityItem> GetParityItem(string id, Fields<ParityItem> fields = default) =>
        id == "missing" ? throw new NotFoundException() : StandardResponses.ReadOneResponse(ParityAnswers.Item(id, "read"), fields);

    [StandardUpdate]
    public static ResourceDocument<ParityItem> UpdateParityItem(string id, ResourceDocument<ParityItem> request) =>
        StandardResponses.UpdateResponse(request.Data with { Id = id });

    [StandardAction]
    public static ResourceDocument<ParityItem> Submit(string id, ParityInput request) =>
        StandardResponses.ActionResponse(ParityAnswers.Item(id, $"{request.Subject} {request.Count}"));

    [StandardAction]
    public static void SubmitOptionally(string id, ParityInput? request)
    {
    }

    [Consumes("application/octet-stream")]
    public static async Task<ParityAddress> UploadFile(string id, HttpRequest request, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, cancellationToken);
        return new ParityAddress { City = $"{id} {buffer.Length}" };
    }

    public static ParityAddress ExchangeForm([FromForm] ParityForm form) => new() { City = $"{form.GrantType} {form.Scope}" };

    [StandardReadMany("by-query")]
    public static ResourceListDocument<ParityItem> ListParityItemsByQuery([AsParameters] ParityQuery query) =>
        StandardResponses.ReadManyResponse<ParityItem>([ParityAnswers.Item("one", $"{query.Code} {query.Count}")]);

    [StandardBulkDelete(Collection, Targeting = Targeting.Ids)]
    public static BulkResult BulkDeleteParityItems(BulkDelete<ParityItem> request) =>
        BulkResult.Affected(request.Ids?.Count ?? 0);

    [StandardDelete]
    public static void DeleteParityItem(string id)
    {
    }
}
