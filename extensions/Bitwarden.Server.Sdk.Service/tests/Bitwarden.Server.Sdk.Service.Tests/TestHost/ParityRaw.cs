using Bitwarden.Server.Sdk.Resources;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

[AcceptsInvalidRequests]
[ParityFault]
public static class ParityRaw
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var raw = endpoints.MapGroup("api/v1/parity-raw").WithStandards();
        raw.MapPost("echo", Echo);
        raw.MapPost("form", Form);
        raw.MapPost("nothing", Nothing);
        raw.MapGet("fault", Fault);
        raw.MapPost("gated", Gated);
        raw.MapPost("unread", Unread);
    }

    public static IResult Echo([FromBody] ParityInput? request) =>
        request is null ? Results.BadRequest(new ParityAddress { City = "nothing read" }) : Results.Ok(request.Subject ?? "none");

    public static IResult Form([FromForm] ParityForm form) => Results.Ok(form.GrantType ?? "none");

    public static void Nothing()
    {
    }

    public static string Fault() => throw new InvalidTimeZoneException("faulted");

    [ParityGate]
    public static IResult Gated([FromBody] ParityInput? request) => Results.Ok(request?.Subject ?? "open");

    public static IResult Unread([FromBody] ParityInput? request, HttpContext http) =>
        Results.Ok(http.Features.Get<UnreadableRequestBody>() is { } unread
            ? System.Text.Encoding.UTF8.GetString(unread.Body.Span)
            : request is null ? "nothing kept" : "read");
}
