using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Turns an exception into the error a bulk response reports it as.
/// </summary>
/// <remarks>
/// The error is the one a single-resource request would get, without an error id, mapped in the order the
/// exception handler uses.
/// </remarks>
public static class BulkFailure
{
    /// <summary>
    /// Describes a resource that failed, by its position in the request.
    /// </summary>
    /// <param name="failure">Why it failed.</param>
    /// <param name="pointer">Where the caller named it: <c>/ids/2</c>, say.</param>
    public static Error At(Exception failure, string pointer) => At(failure, pointer, []);

    /// <summary>
    /// Describes a resource that failed, by its position in the request, translating a library's
    /// exception as the exception handler would.
    /// </summary>
    /// <remarks>
    /// An exception that provides its own errors is reported by the first of them, with the status
    /// the exception carries and the pointer given here.
    /// </remarks>
    /// <param name="failure">Why it failed.</param>
    /// <param name="pointer">Where the caller named it: <c>/ids/2</c>, say.</param>
    /// <param name="translators">Say which platform exception a library's exception means.</param>
    public static Error At(Exception failure, string pointer, IEnumerable<IExceptionTranslator> translators)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(translators);

        var answered = ErrorResponseExceptionHandler.Translate(failure, translators);

        if (answered is IProvideErrors provided && provided.Errors.Count > 0)
        {
            return provided.Errors[0] with
            {
                Status = provided.StatusCode.ToString(),
                Source = new ErrorSource { Pointer = pointer },
            };
        }

        var (status, code, title, detail, _) = ErrorResponseExceptionHandler.MapExceptionToError(answered);

        return new Error
        {
            Status = status.ToString(),
            Code = code,
            Title = title,
            // No error id is set here, so the caller is not asked to quote one.
            Detail = detail == ErrorDetails.InternalError ? "An unexpected error occurred." : detail,
            Source = new ErrorSource { Pointer = pointer },
        };
    }
}
