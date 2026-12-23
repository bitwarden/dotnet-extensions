using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bitwarden.Server.Sdk.Resources.Tests;

/// <summary>
/// How an exception is answered: a library's exception that means one of the platform's is answered
/// as that one, and a dependency that is down is answered as unavailable without disclosing how it
/// failed.
/// </summary>
public sealed class ErrorResponseExceptionHandlerTests
{
    [Fact]
    public async Task Handle_ATranslatedException_IsAnsweredAsWhatItMeans()
    {
        var (status, error) = await HandleTranslated(new LibraryRefusal(), new ToConflict());

        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal("conflict", error.GetProperty("code").GetString());
        Assert.Equal("The request conflicts with the current state.", error.GetProperty("title").GetString());
        Assert.Equal("The resource has changed since it was last read. Read it again and retry.", error.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Handle_AnExceptionNoTranslatorKnows_IsAFaultOfOurs()
    {
        var (status, error) = await HandleTranslated(new InvalidOperationException("internal note"), new ToConflict());

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.Equal(ErrorCodes.InternalError, error.GetProperty("code").GetString());
        Assert.Equal(ErrorTitles.InternalError, error.GetProperty("title").GetString());
        Assert.Equal(Bitwarden.Server.Sdk.Errors.ErrorDetails.InternalError, error.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Handle_TwoTranslatorsKnowTheException_TheFirstAnswers()
    {
        var (status, _) = await HandleTranslated(new LibraryRefusal(), new ToConflict(), new ToNotFound());

        Assert.Equal(StatusCodes.Status409Conflict, status);
    }

    [Fact]
    public async Task Handle_ProvidedErrors_WritesEachUnderTheStatusTheExceptionChose()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var exception = new ProvidedErrors(
            StatusCodes.Status400BadRequest,
            [new Error { Code = "first", Detail = "One." }, new Error { Code = "second", Detail = "Two." }]);

        await new ErrorResponseExceptionHandler(NullLogger<ErrorResponseExceptionHandler>.Instance, [])
            .TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        var errors = document.RootElement.GetProperty("errors");
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Equal(["first", "second"], errors.EnumerateArray().Select(error => error.GetProperty("code").GetString()));
        Assert.Equal(["One.", "Two."], errors.EnumerateArray().Select(error => error.GetProperty("detail").GetString()));
    }

    [Fact]
    public async Task Handle_InvalidRequest_UnprocessableWithItsCodeAndPointer()
    {
        var (status, error) = await Handle(
            new InvalidRequestException("A name is required.", "/data/attributes/name", ErrorCodes.FieldRequired));

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal(ErrorCodes.FieldRequired, error.GetProperty("code").GetString());
        Assert.Equal("A name is required.", error.GetProperty("detail").GetString());
        Assert.Equal("/data/attributes/name", error.GetProperty("source").GetProperty("pointer").GetString());
    }

    [Fact]
    public async Task Handle_NotFound_NotFoundWithItsMessageAndNoErrorId()
    {
        var (status, error) = await Handle(new NotFoundException("No widget with that name exists."));

        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.Equal(ErrorCodes.NotFound, error.GetProperty("code").GetString());
        Assert.Equal(ErrorTitles.NotFound, error.GetProperty("title").GetString());
        Assert.Equal("No widget with that name exists.", error.GetProperty("detail").GetString());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("id").ValueKind);
    }

    // The standards' 503, never the 500 that says this service has a bug.
    [Fact]
    public async Task Handle_DependencyUnavailable_ServiceUnavailableNamingIt()
    {
        var (status, error) = await Handle(ServiceUnavailableException.Unreachable(
            "inventory-service", new HttpRequestException("Connection refused (inventory.internal:443)")));

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status);
        Assert.Equal("503", error.GetProperty("status").GetString());
        Assert.Equal("service-unavailable", error.GetProperty("code").GetString());
        Assert.Equal("The inventory-service service could not be reached.", error.GetProperty("detail").GetString());
    }

    // The caller learns which service, not how it is reached.
    [Fact]
    public async Task Handle_DependencyUnavailable_NothingOfTheFailureDisclosed()
    {
        var (_, error) = await Handle(ServiceUnavailableException.Unreachable(
            "inventory-service", new HttpRequestException("Connection refused (inventory.internal:443)")));

        Assert.DoesNotContain("inventory.internal", error.GetRawText(), StringComparison.Ordinal);
    }

    // An operator correlates the report with the logged failure by this.
    [Fact]
    public async Task Handle_DependencyUnavailable_CarriesTheErrorId()
    {
        var (_, error) = await Handle(ServiceUnavailableException.Answered("pricing-service", 503), traceIdentifier: "trace-1");

        Assert.Equal("trace-1", error.GetProperty("id").GetString());
    }

    // The server refuses a body over its size limit, or one cut off, while the body is read, and chooses the status itself.
    [Theory]
    [InlineData("Request body too large.", StatusCodes.Status413PayloadTooLarge)]
    [InlineData("Unexpected end of request content.", StatusCodes.Status400BadRequest)]
    public async Task Handle_BodyTheServerRefused_AnsweredWithTheServersStatus(string message, int refused)
    {
        var (status, error) = await Handle(new BadHttpRequestException(message, refused));

        Assert.Equal(refused, status);
        Assert.Equal(refused.ToString(System.Globalization.CultureInfo.InvariantCulture), error.GetProperty("status").GetString());
        Assert.Equal("invalid-request", error.GetProperty("code").GetString());
        Assert.Equal("The request cannot be handled.", error.GetProperty("title").GetString());
        Assert.Equal("The request cannot be handled as sent.", error.GetProperty("detail").GetString());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("id").ValueKind);
    }

    public static TheoryData<Exception, int, string, string> AuthorizationRefusals() => new()
    {
        { new UnauthenticatedException("The token expired."), StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated, ErrorTitles.Unauthenticated },
        { new ForbiddenException("Not yours."), StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, ErrorTitles.Forbidden },
    };

    [Theory]
    [MemberData(nameof(AuthorizationRefusals))]
    public async Task Handle_CallerUnauthenticatedOrForbidden_AnsweredAsThatWithItsMessage(Exception refusal, int expected, string code, string title)
    {
        var (status, error) = await Handle(refusal);

        Assert.Equal(expected, status);
        Assert.Equal(expected.ToString(System.Globalization.CultureInfo.InvariantCulture), error.GetProperty("status").GetString());
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(title, error.GetProperty("title").GetString());
        Assert.Equal(refusal.Message, error.GetProperty("detail").GetString());
    }

    // A caller's mistake is not a fault of ours, and logging it as one would bury the faults.
    [Theory]
    [MemberData(nameof(CallerMistakes))]
    public async Task Handle_CallersMistake_LoggedAtDebug(Exception exception)
    {
        var logger = new RecordingLogger();

        await Handle(exception, logger: logger);

        Assert.Equal(LogLevel.Debug, Assert.Single(logger.Levels));
    }

    public static TheoryData<Exception> CallerMistakes() =>
    [
        new UnauthenticatedException(),
        new ForbiddenException(),
        new NotFoundException(),
        new ConflictException(),
        new InvalidRequestException("Not a permitted value."),
        new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge),
        new BadHttpRequestException("Unexpected end of request content.", StatusCodes.Status400BadRequest),
        new ProvidedErrors(StatusCodes.Status400BadRequest, [new Error { Code = ErrorCodes.InvalidRequest }]),
        new ProvidedErrors(StatusCodes.Status429TooManyRequests, [new Error { Code = "too-many-requests" }]),
    ];

    [Theory]
    [MemberData(nameof(Faults))]
    public async Task Handle_FaultOfOurs_LoggedAtError(Exception exception)
    {
        var logger = new RecordingLogger();

        await Handle(exception, logger: logger);

        Assert.Equal(LogLevel.Error, Assert.Single(logger.Levels));
    }

    public static TheoryData<Exception> Faults() =>
    [
        new InvalidOperationException(),
        ServiceUnavailableException.Answered("pricing-service", 503),
    ];

    [Fact]
    public async Task Handle_PendingService_NotImplementedWithItsMessage()
    {
        var exception = new PendingServiceException("mail-provider", "send an email");

        var (status, error) = await Handle(exception);

        Assert.Equal(StatusCodes.Status501NotImplemented, status);
        Assert.Equal("not-implemented", error.GetProperty("code").GetString());
        Assert.Equal(exception.Message, error.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Handle_NotImplemented_NotImplementedWithTheStandardDetail()
    {
        var (status, error) = await Handle(new NotImplementedException("internal note"));

        Assert.Equal(StatusCodes.Status501NotImplemented, status);
        Assert.Equal("not-implemented", error.GetProperty("code").GetString());
        Assert.Equal(Bitwarden.Server.Sdk.Errors.ErrorDetails.NotImplemented, error.GetProperty("detail").GetString());
    }

    // A stub being reached is worth noticing, but it is not a fault.
    [Fact]
    public async Task Handle_NotImplemented_LoggedAtWarning()
    {
        var logger = new RecordingLogger();

        await Handle(new NotImplementedException(), logger: logger);

        Assert.Equal(LogLevel.Warning, Assert.Single(logger.Levels));
    }

    // A second document written over a response already on its way would be malformed.
    [Fact]
    public async Task Handle_ResponseAlreadyStarted_LeftForTheHost()
    {
        var context = new DefaultHttpContext();
        context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(new StartedResponse());

        var handled = await new ErrorResponseExceptionHandler(NullLogger<ErrorResponseExceptionHandler>.Instance, [])
            .TryHandleAsync(context, new InvalidOperationException(), TestContext.Current.CancellationToken);

        Assert.False(handled);
    }

    private static async Task<(int Status, JsonElement Error)> Handle(
        Exception exception,
        string traceIdentifier = "trace",
        ILogger<ErrorResponseExceptionHandler>? logger = null)
    {
        var context = new DefaultHttpContext { TraceIdentifier = traceIdentifier };
        context.Response.Body = new MemoryStream();

        var handled = await new ErrorResponseExceptionHandler(logger ?? NullLogger<ErrorResponseExceptionHandler>.Instance, [])
            .TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        Assert.True(handled);
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);

        return (context.Response.StatusCode, document.RootElement.GetProperty("errors")[0].Clone());
    }

    private static async Task<(int Status, JsonElement Error)> HandleTranslated(Exception exception, params IExceptionTranslator[] translators)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await new ErrorResponseExceptionHandler(NullLogger<ErrorResponseExceptionHandler>.Instance, translators)
            .TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);

        return (context.Response.StatusCode, document.RootElement.GetProperty("errors")[0].Clone());
    }

    private sealed class LibraryRefusal : Exception;

    private sealed class ProvidedErrors(int statusCode, IReadOnlyList<Error> errors) : Exception, IProvideErrors
    {
        public int StatusCode => statusCode;

        public IReadOnlyList<Error> Errors => errors;
    }

    private sealed class StartedResponse : Microsoft.AspNetCore.Http.Features.HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    private sealed class RecordingLogger : ILogger<ErrorResponseExceptionHandler>
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }

    private sealed class ToConflict : IExceptionTranslator
    {
        public Exception? Translate(Exception exception) => exception is LibraryRefusal ? new ConflictException() : null;
    }

    private sealed class ToNotFound : IExceptionTranslator
    {
        public Exception? Translate(Exception exception) => exception is LibraryRefusal ? new NotFoundException() : null;
    }
}
