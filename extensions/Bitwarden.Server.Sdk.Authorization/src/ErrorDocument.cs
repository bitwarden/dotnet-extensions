using System.Globalization;
using System.Net.Mime;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Writes a refusal as the standard error document, the one shape every refusal in this package takes.
/// </summary>
internal static class ErrorDocument
{
    /// <summary>
    /// Writes <paramref name="status"/> with its code and title, and the header that caused it when one did.
    /// </summary>
    internal static async Task WriteAsync(HttpContext http, int status, string detail, string? header = null)
    {
        http.Response.StatusCode = status;
        http.Response.ContentType = MediaTypeNames.Application.Json;

        await http.Response.WriteAsJsonAsync(new ErrorResponse
        {
            Errors =
            [
                new Error
                {
                    Status = status.ToString(CultureInfo.InvariantCulture),
                    Code = status switch
                    {
                        StatusCodes.Status401Unauthorized => ErrorCodes.Unauthenticated,
                        StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
                        StatusCodes.Status404NotFound => ErrorCodes.NotFound,
                        _ => ErrorCodes.InvalidRequest,
                    },
                    Title = status switch
                    {
                        StatusCodes.Status401Unauthorized => ErrorTitles.Unauthenticated,
                        StatusCodes.Status403Forbidden => ErrorTitles.Forbidden,
                        StatusCodes.Status404NotFound => ErrorTitles.NotFound,
                        _ => ErrorTitles.InvalidRequest,
                    },
                    Detail = detail,
                    Source = header is null ? null : new ErrorSource { Header = header },
                },
            ],
        });
    }
}
