using System.Net.Mime;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Turns any exception that reaches the pipeline into the standard error document.
/// </summary>
/// <remarks>
/// An unrecognized exception becomes a <c>500</c> that describes nothing. Its cause is logged
/// against the identifier the response carries.
/// </remarks>
/// <param name="logger">Records each fault against the identifier its response carries.</param>
/// <param name="translators">Say which platform exception a library's exception means.</param>
internal sealed class ErrorResponseExceptionHandler(
    ILogger<ErrorResponseExceptionHandler> logger,
    IEnumerable<IExceptionTranslator> translators)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // A response already started cannot be replaced; the host aborts it.
        if (httpContext.Response.HasStarted)
        {
            return false;
        }

        // Only the answer is translated: the log keeps the original exception.
        var answered = Translate(exception, translators);

        var errorId = httpContext.TraceIdentifier;

        if (answered is IProvideErrors provided)
        {
            Log(provided.StatusCode, exception, errorId, httpContext);
            await Write(httpContext, provided.StatusCode, provided.Errors, cancellationToken);

            return true;
        }

        var (status, code, title, detail, pointer) = MapExceptionToError(answered);

        Log(status, exception, errorId, httpContext);

        await Write(
            httpContext,
            status,
            [
                new Error
                {
                    // Only a fault of ours is worth quoting back to us.
                    Id = status >= StatusCodes.Status500InternalServerError ? errorId : null,
                    Status = status.ToString(),
                    Code = code,
                    Title = title,
                    Detail = detail,
                    Source = pointer is null ? null : new ErrorSource { Pointer = pointer },
                },
            ],
            cancellationToken);

        return true;
    }

    /// <summary>
    /// Translates a library's exception with the first translator that recognizes it, or returns it unchanged.
    /// </summary>
    /// <param name="exception">The exception to translate.</param>
    /// <param name="translators">Say which platform exception a library's exception means.</param>
    internal static Exception Translate(Exception exception, IEnumerable<IExceptionTranslator> translators) =>
        translators
            .Select(translator => translator.Translate(exception))
            .FirstOrDefault(translated => translated is not null) ?? exception;

    /// <summary>
    /// Maps an exception to the status and error the caller is sent.
    /// </summary>
    /// <remarks>
    /// The message of an exception a service raises deliberately (not found, forbidden,
    /// unauthenticated, conflict, invalid request, pending service) reaches the caller as written,
    /// so it must hold nothing the caller may not read. An unrecognized exception's message is only
    /// logged.
    /// </remarks>
    internal static (int Status, string Code, string Title, string Detail, string? Pointer) MapExceptionToError(Exception exception) =>
        exception switch
        {
            NotFoundException => (
                StatusCodes.Status404NotFound,
                ErrorCodes.NotFound,
                ErrorTitles.NotFound,
                exception.Message,
                null),

            ForbiddenException => (
                StatusCodes.Status403Forbidden,
                ErrorCodes.Forbidden,
                ErrorTitles.Forbidden,
                exception.Message,
                null),

            UnauthenticatedException => (
                StatusCodes.Status401Unauthorized,
                ErrorCodes.Unauthenticated,
                ErrorTitles.Unauthenticated,
                exception.Message,
                null),

            ConflictException => (
                StatusCodes.Status409Conflict,
                ErrorCodes.Conflict,
                ErrorTitles.Conflict,
                exception.Message,
                null),

            InvalidRequestException invalid => (
                StatusCodes.Status422UnprocessableEntity,
                invalid.Code,
                ErrorTitles.InvalidValue,
                exception.Message,
                invalid.Pointer),

            PendingServiceException pending => (
                StatusCodes.Status501NotImplemented,
                ErrorCodes.NotImplemented,
                ErrorTitles.NotImplemented,
                pending.Message,
                null),

            // Its detail names the service and nothing of how it is reached, so it is safe to send.
            ServiceUnavailableException unavailable => (
                StatusCodes.Status503ServiceUnavailable,
                ErrorCodes.ServiceUnavailable,
                ErrorTitles.ServiceUnavailable,
                unavailable.Detail,
                null),

            // The server refused the body while reading it, and already chose the status: 413 for one
            // over the size limit, 400 for one cut off.
            BadHttpRequestException refused => (
                refused.StatusCode,
                ErrorCodes.InvalidRequest,
                ErrorTitles.InvalidRequest,
                ErrorDetails.InvalidRequest,
                null),

            NotImplementedException => (
                StatusCodes.Status501NotImplemented,
                ErrorCodes.NotImplemented,
                ErrorTitles.NotImplemented,
                ErrorDetails.NotImplemented,
                null),

            _ => (
                StatusCodes.Status500InternalServerError,
                ErrorCodes.InternalError,
                ErrorTitles.InternalError,
                ErrorDetails.InternalError,
                null),
        };

    private static async Task Write(
        HttpContext httpContext,
        int status,
        IReadOnlyList<Error> errors,
        CancellationToken cancellationToken)
    {
        httpContext.Response.StatusCode = status;
        httpContext.Response.ContentType = MediaTypeNames.Application.Json;

        await httpContext.Response.WriteAsJsonAsync(new ErrorResponse { Errors = errors }, cancellationToken);
    }

    /// <summary>
    /// Logs at the severity the outcome deserves.
    /// </summary>
    private void Log(int status, Exception exception, string errorId, HttpContext httpContext)
    {
        var level = status switch
        {
            StatusCodes.Status501NotImplemented => LogLevel.Warning,
            >= StatusCodes.Status500InternalServerError => LogLevel.Error,
            _ => LogLevel.Debug,
        };

        logger.Log(
            level,
            exception,
            "{Status} for {Method} {Path} ({ErrorId}).",
            status,
            httpContext.Request.Method,
            httpContext.Request.Path,
            errorId);
    }
}
