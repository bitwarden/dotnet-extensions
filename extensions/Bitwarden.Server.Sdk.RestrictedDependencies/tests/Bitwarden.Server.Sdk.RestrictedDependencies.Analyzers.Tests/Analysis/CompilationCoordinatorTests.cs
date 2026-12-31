using System.Globalization;
using Microsoft.CodeAnalysis.Testing;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Analysis;

public class CompilationCoordinatorTests
{
    [Fact]
    public async Task OrphanedBaseline_ReportsAttributeInvalidWithoutLocation()
    {
        // There is no attribute left to point at, so the diagnostic carries no location.
        await new AnalyzerHarness()
            .WithBaselineJson(new BudgetModel("Test.IWidget", [], []).Serialize(), "Test.IWidget")
            .WithSource("/repo/src/Core/IWidget.cs", """
                namespace Test;

                public interface IWidget
                {
                }
                """)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.AttributeInvalid)
                .WithArguments("Baseline 'baselines/Test.IWidget.json' is orphaned: 'Test.IWidget' no longer carries [RestrictedDependency]. Delete the file or restore the attribute."))
            .RunAsync();
    }

    [Fact]
    public async Task SeedTypesWithoutTheObservationChannel_StaysEnforcing_AndReportsAttributeInvalid()
    {
        var diagnostics = await ToolHost.RunAsync(observe: true, enableObservations: false);

        Assert.Contains(
            diagnostics,
            d => d.Id == DiagnosticDescriptors.AttributeInvalid.Id
                && d.GetMessage(CultureInfo.InvariantCulture).Contains(AnalyzerConfigConstants.SeedTypes, StringComparison.Ordinal)
                && d.GetMessage(CultureInfo.InvariantCulture).Contains("stays enforcing", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SeedTypesWithoutTheObservationChannel_StillGatesAgainstTheCommittedBaselines()
    {
        var diagnostics = await ToolHost.RunAsync(
            observe: true,
            enableObservations: false,
            seedTypes: "Test.IWidget",
            baselineJson: SampleProjectFixture.Baseline());

        // The committed baseline records no uses, so the sample consumer's injection is over
        // budget. Seeding off the key would have left IUserService unrestricted and silent.
        Assert.Contains(diagnostics, d => d.Id == DiagnosticConstants.Injection);
    }

    [Fact]
    public async Task AnalysisEnabled_WithNoBaselineSupplied_ReportsAttributeInvalid()
    {
        await new AnalyzerHarness()
            .WithConsumer("""
                namespace Test;

                public class Consumer
                {
                }
                """)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.AttributeInvalid)
                .WithArguments($"Project '{SampleProjectFixture.Project}' has RestrictedDependencyAnalysis enabled but no baseline was supplied, so nothing is gated; set RestrictedDependencyBaselinesPath for this project, or turn RestrictedDependencyAnalysis off for it."))
            .RunAsync();
    }

    [Fact]
    public async Task MalformedBaseline_InAConsumingProject_ReportsOnlyTheMalformedBaseline()
    {
        await new AnalyzerHarness()
            .WithBaselineJson($"{{ \"type\": \"{SampleProjectFixture.Type}\", \"sites\": 3 }}")
            .WithConsumer("""
                namespace Test;

                public class Consumer
                {
                }
                """)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.AttributeInvalid)
                .WithArguments($"Baseline 'baselines/{SampleProjectFixture.Type}.json' is malformed: 'declaredMembers' must be an array."))
            .RunAsync();
    }

    [Fact]
    public async Task InEnforceMode_NoObservationsAreBuilt()
    {
        // Enforce mode is every real build. Even with the channel turned on it stays silent, so
        // the rows cost nothing to produce when nobody is reading them. The baseline restricts
        // IUserService, so the sample consumer's uses are recorded and there are rows to withhold.
        var diagnostics = await ToolHost.RunAsync(observe: false, enableObservations: true, baselineJson: SampleProjectFixture.Baseline());

        Assert.DoesNotContain(diagnostics, d => d.Id == DiagnosticDescriptors.Observation.Id);
    }
}
