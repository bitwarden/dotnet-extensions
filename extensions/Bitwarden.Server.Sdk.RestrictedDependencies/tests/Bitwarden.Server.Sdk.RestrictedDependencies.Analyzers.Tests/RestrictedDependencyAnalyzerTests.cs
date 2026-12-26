namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests;

public class RestrictedDependencyAnalyzerTests
{
    [Fact]
    public async Task OutOfScopeProject_ReportsNothing()
    {
        await new AnalyzerHarness(enabled: false)
            .WithService()
            .WithConsumer(SampleProjectFixture.MinimalConsumer)
            .RunAsync();
    }
}
