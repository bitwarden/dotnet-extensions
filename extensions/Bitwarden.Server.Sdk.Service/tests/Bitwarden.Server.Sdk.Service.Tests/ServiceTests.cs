using System.Collections.Concurrent;
using System.Net;
using Bitwarden.Server.Sdk.Service.Tests.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Service.Tests;

// The redirect is relative so that a browser behind a proxy stays on the address it used. ASP.NET's request lines are
// off by default because they carry the query string, which can hold a credential.
public sealed class ServiceTests
{
    private const string DocumentationIndex = "/docs/index.html";
    private const string Credential = "a-credential-carried-in-the-query";

    // No token at all: the redirect must not depend on one, and must not meet the fallback policy.
    [Theory]
    [InlineData(false, "GET")]
    [InlineData(false, "HEAD")]
    [InlineData(true, "GET")]
    [InlineData(true, "HEAD")]
    public async Task Root_Unauthenticated_RedirectsToTheDocumentation(bool productService, string method)
    {
        await using var service = await SessionHost.StartAsync(productService);
        using var request = new HttpRequestMessage(new HttpMethod(method), "/");

        using var response = await service.Client().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.False(response.Headers.Location.IsAbsoluteUri, "The Location must be relative.");
        Assert.Equal(DocumentationIndex, response.Headers.Location.OriginalString);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DocumentationIndex_Unauthenticated_IsServed(bool productService)
    {
        await using var service = await SessionHost.StartAsync(productService);

        using var response = await service.Client().GetAsync(DocumentationIndex, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // A convenience of the platform's, not part of any service's API.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenApi_Root_IsNotDocumented(bool productService)
    {
        await using var service = await SessionHost.StartAsync(productService);

        using var document = await ProductServiceAttributeTests.OpenApi(service);

        var paths = document.RootElement.GetProperty("paths");
        Assert.False(paths.TryGetProperty("/", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARequest_ByDefault_LeavesItsQueryOutOfTheLog(bool productService)
    {
        var logged = await Logged(productService, configuration: null);

        Assert.DoesNotContain(logged, line => line.Contains(Credential, StringComparison.Ordinal));
    }

    // The control: the same request, with the category opened, writes the query; so the test above
    // is a test of the default and not of a request that logs nothing anyway.
    [Fact]
    public async Task ARequest_WhereTheServiceOpensTheCategory_IsLoggedWithItsQuery()
    {
        var logged = await Logged(
            productService: false,
            new Dictionary<string, string?> { [Service.RequestLineLogLevelKey] = "Information" });

        Assert.Contains(logged, line => line.Contains(Credential, StringComparison.Ordinal));
    }

    // The console writes scopes unless a deployment says otherwise, so a line shows whom its request was about.
    [Fact]
    public async Task ConsoleLogging_ByDefault_IncludesScopes()
    {
        await using var service = await SessionHost.StartAsync(productService: false);

        Assert.True(service.Resolve<IConfiguration>().GetValue<bool>("Logging:Console:IncludeScopes"));
    }

    [Theory]
    [InlineData("Widget Service")]
    [InlineData("widget_service")]
    [InlineData("-widgets")]
    [InlineData("widgets-")]
    [InlineData("widget--service")]
    public void Construct_ANameThatIsNotASlug_Throws(string name)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Named(name, "Widget Service"));

        Assert.Equal("name", exception.ParamName);
        Assert.Equal(
            $"A service name must be lowercase letters, digits and hyphens; '{name}' is not. "
            + "The human-readable form belongs in the title. (Parameter 'name')",
            exception.Message);
    }

    [Theory]
    [InlineData("", "Widget Service", "name")]
    [InlineData(" ", "Widget Service", "name")]
    [InlineData("widget-service", "", "title")]
    public void Construct_ABlankNameOrTitle_Throws(string name, string title, string parameter) =>
        Assert.Equal(parameter, Assert.ThrowsAny<ArgumentException>(() => new Named(name, title)).ParamName);

    [Fact]
    public void Construct_ASlugAndATitle_AreKept()
    {
        var service = new Named("widget-service2", "Widget Service");

        Assert.Equal("widget-service2", service.GivenName);
        Assert.Equal("Widget Service", service.GivenTitle);
    }

    private static async Task<IReadOnlyCollection<string>> Logged(
        bool productService,
        IReadOnlyDictionary<string, string?>? configuration)
    {
        var lines = new LinesLogger();
        await using (var service = await SessionHost.StartAsync(
            productService,
            configuration,
            services => services.AddSingleton<ILoggerProvider>(lines)))
        {
            using var response = await service.Client().GetAsync(
                $"/docs/index.html?token={Credential}",
                TestContext.Current.CancellationToken);
        }

        return lines.Lines;
    }

    private sealed class Named(string name, string title) : Service(name, title, [])
    {
        public string GivenName => Name;

        public string GivenTitle => Title;
    }

    private sealed class LinesLogger : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyCollection<string> Lines => _lines;

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue(formatter(state, exception));

        public void Dispose()
        {
        }
    }
}
