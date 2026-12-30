using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// Turns an unsuccessful response into the exception it means.
/// </summary>
/// <remarks>
/// <para>
/// The error's code decides the exception, the same type the service itself threw. A service that cannot be reached,
/// does not answer in time, or answers <c>502</c>, <c>503</c> or <c>504</c> is a
/// <see cref="ServiceUnavailableException"/> naming it.
/// </para>
/// <para>
/// Must be the outermost handler: the time allowed covers obtaining the call's tokens as well as the call. Identity
/// failing then is named as Identity (<see cref="ServiceTokenProvider.Issuer"/>), never as the callee.
/// </para>
/// <para>
/// The time allowed is kept here rather than on the <see cref="HttpClient"/>, which cannot tell a dependency that did
/// not answer from a caller that stopped waiting.
/// </para>
/// </remarks>
/// <param name="service">The service this client calls, for what the caller is told.</param>
/// <param name="timeout">How long a call may take.</param>
internal sealed class ServiceFaultHandler(string service, TimeSpan timeout) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        request.Options.Set(Deadline, new CallDeadline(cancellationToken, deadline.Token));

        try
        {
            response = await base.SendAsync(request, deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Still waiting on Identity for the call's token, so the callee was never asked.
            throw request.Options.TryGetValue(Stage, out var obtaining) && obtaining is not null
                ? new ServiceUnavailableException(
                    ServiceTokenProvider.Issuer,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"did not issue {obtaining} for calls to {service} within {timeout.TotalSeconds:0.###} seconds"))
                : ServiceUnavailableException.TimedOut(service, timeout);
        }
        catch (HttpRequestException exception)
        {
            throw ServiceUnavailableException.Unreachable(service, exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        // A callee that sends its status and then stalls its error document is not answering in time.
        using (response)
        {
            try
            {
                throw await RefusalAsync(request, response, deadline.Token);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw ServiceUnavailableException.TimedOut(service, timeout);
            }
        }
    }

    /// <summary>
    /// The exception an unsuccessful response means.
    /// </summary>
    private async Task<Exception> RefusalAsync(
        HttpRequestMessage request,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        // Not the caller's conflict: the callee hasn't answered this write yet.
        if (Transient.StillRunning(request, response))
        {
            return new ServiceUnavailableException(service, "is still finishing an earlier attempt of this write");
        }

        if (response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
        {
            return ServiceUnavailableException.Answered(service, (int)response.StatusCode);
        }

        var document = await ReadAsync(response, cancellationToken);
        var error = document?.Errors.FirstOrDefault();

        return Translate(response.StatusCode, error, document);
    }

    /// <summary>
    /// The call's deadline and its caller's cancellation, for the handlers inside this one to tell apart.
    /// </summary>
    private static readonly HttpRequestOptionsKey<CallDeadline?> Deadline = new("Bitwarden.Client.Deadline");

    /// <summary>
    /// Whether the call's deadline has passed while its caller still waits: the callee not answering in time, as opposed
    /// to the caller giving up.
    /// </summary>
    /// <param name="request">The call.</param>
    internal static bool DeadlinePassed(HttpRequestMessage request) =>
        request.Options.TryGetValue(Deadline, out var deadline)
        && deadline is { } call
        && call.Deadline.IsCancellationRequested
        && !call.Caller.IsCancellationRequested;

    private sealed record CallDeadline(CancellationToken Caller, CancellationToken Deadline);

    /// <summary>
    /// What the call is waiting on Identity for, while it is; set by the handlers inside this one.
    /// </summary>
    private static readonly HttpRequestOptionsKey<string?> Stage = new("Bitwarden.Client.Obtaining");

    /// <summary>
    /// Marks <paramref name="request"/> as waiting on Identity for <paramref name="what"/>, so the deadline passing
    /// then is reported as Identity not answering rather than the callee. Cleared by <see cref="Obtained"/> once it
    /// has, and only then: a failure leaves the mark for this handler to read.
    /// </summary>
    /// <param name="request">The call.</param>
    /// <param name="what">What is being obtained, completing "did not issue …".</param>
    internal static void Obtaining(HttpRequestMessage request, string what) => request.Options.Set(Stage, what);

    /// <summary>
    /// Clears <see cref="Obtaining"/>: the call is no longer waiting on Identity.
    /// </summary>
    /// <param name="request">The call.</param>
    internal static void Obtained(HttpRequestMessage request) => request.Options.Set(Stage, null);

    private static async Task<ErrorResponse?> ReadAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var document = await response.Content.ReadFromJsonAsync(
                ServiceClientJsonContext.Default.ErrorResponse, cancellationToken);

            return document is { Errors: not null } ? document : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or InvalidOperationException)
        {
            // Not an error document (a proxy's HTML page), one cut off, or one in a charset .NET doesn't know, which is
            // the InvalidOperationException. The status is reported instead.
            return null;
        }
    }

    private static Exception Detailed(Error error, Func<string, Exception> with, Func<Exception> without) =>
        string.IsNullOrWhiteSpace(error.Detail) ? without() : with(error.Detail);

    private static Exception Translate(HttpStatusCode status, Error? error, ErrorResponse? document) =>
        error?.Code switch
        {
            ErrorCodes.NotFound => Detailed(error, detail => new NotFoundException(detail), () => new NotFoundException()),
            ErrorCodes.Conflict => Detailed(error, detail => new ConflictException(detail), () => new ConflictException()),
            ErrorCodes.Unauthenticated => new UnauthenticatedException(error.Detail),
            ErrorCodes.Forbidden => new ForbiddenException(error.Detail),
            ErrorCodes.NotImplemented => new NotImplementedException(error.Detail),
            ErrorCodes.FieldRequired or ErrorCodes.InvalidType or ErrorCodes.InvalidValue
                or ErrorCodes.InvalidShape or ErrorCodes.MalformedJson or ErrorCodes.AlreadyExists
                or ErrorCodes.InvalidResourceType
                when status == HttpStatusCode.UnprocessableEntity && document is { Errors.Count: > 1 } =>
                new RequestRefusedException(document.Errors),
            ErrorCodes.FieldRequired or ErrorCodes.InvalidType or ErrorCodes.InvalidValue
                or ErrorCodes.InvalidShape or ErrorCodes.MalformedJson or ErrorCodes.AlreadyExists
                or ErrorCodes.InvalidResourceType =>
                new InvalidRequestException(error.Detail ?? string.Empty, error.Source?.Pointer, error.Code),
            _ => new ServiceCallException(
                status,
                $"The service answered {(int)status} {status}.",
                document),
        };
}
