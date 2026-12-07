using System.Globalization;
using System.Net.Mime;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.RateLimiting;

/// <summary>
/// The platform's refusal body: its error document, code <see cref="ErrorCodes.TooManyRequests"/>.
/// </summary>
internal sealed class PlatformIpRateLimitRefusal : IIpRateLimitRefusal
{
    public Task WriteAsync(HttpContext http, string message)
    {
        http.Response.ContentType = MediaTypeNames.Application.Json;

        return http.Response.WriteAsJsonAsync(
            new ErrorResponse
            {
                Errors =
                [
                    new Error
                    {
                        Status = http.Response.StatusCode.ToString(CultureInfo.InvariantCulture),
                        Code = ErrorCodes.TooManyRequests,
                        Title = ErrorTitles.TooManyRequests,
                        Detail = message,
                    },
                ],
            },
            http.RequestAborted);
    }
}
