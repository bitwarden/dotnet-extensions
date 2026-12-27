using Bitwarden.Server.Sdk.Idempotency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

// Left out of the OpenAPI document, so the parity suite's recorded document doesn't change.
public static class IdempotencyProbes
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var probes = endpoints.MapGroup("api/v1/idempotency-probes").ExcludeFromDescription();
        probes.MapPost("", Write);
        probes.MapPut("{id}", Replace);
        probes.MapPost("ignored", WriteIgnoringKeys);
        probes.MapPost("failing", Fail);
        probes.MapPost("throwing", Throw);
        probes.MapPost("slow", WriteSlowly);
    }

    [AcceptsIdempotencyKey]
    public static Created<IdempotencyProbeAnswer> Write(IdempotencyProbeNote note, [FromServices] IdempotencyProbeCounter counter)
    {
        var count = counter.Increment();
        return TypedResults.Created($"/api/v1/idempotency-probes/{count}", new IdempotencyProbeAnswer(count, note.Note));
    }

    [AcceptsIdempotencyKey]
    public static Ok<IdempotencyProbeAnswer> Replace(string id, IdempotencyProbeNote note, [FromServices] IdempotencyProbeCounter counter) =>
        TypedResults.Ok(new IdempotencyProbeAnswer(counter.Increment(), $"{id}:{note.Note}"));

    public static Ok<IdempotencyProbeAnswer> WriteIgnoringKeys(IdempotencyProbeNote note, [FromServices] IdempotencyProbeCounter counter) =>
        TypedResults.Ok(new IdempotencyProbeAnswer(counter.Increment(), note.Note));

    [AcceptsIdempotencyKey]
    public static StatusCodeHttpResult Fail([FromServices] IdempotencyProbeCounter counter)
    {
        counter.Increment();
        return TypedResults.StatusCode(StatusCodes.Status500InternalServerError);
    }

    [AcceptsIdempotencyKey]
    public static Ok Throw([FromServices] IdempotencyProbeCounter counter)
    {
        counter.Increment();
        throw new InvalidOperationException("The probe failed.");
    }

    [AcceptsIdempotencyKey]
    public static async Task<Ok<IdempotencyProbeAnswer>> WriteSlowly(IdempotencyProbeNote note, [FromServices] IdempotencyProbeCounter counter)
    {
        var count = counter.Increment();
        await counter.Gate.Task;
        return TypedResults.Ok(new IdempotencyProbeAnswer(count, note.Note));
    }
}

public sealed record IdempotencyProbeNote(string? Note);

public sealed record IdempotencyProbeAnswer(int Count, string? Note);
