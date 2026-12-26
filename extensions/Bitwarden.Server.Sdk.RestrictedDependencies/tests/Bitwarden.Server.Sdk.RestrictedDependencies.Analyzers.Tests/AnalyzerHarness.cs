using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests;

internal sealed class AnalyzerHarness : CSharpAnalyzerTest<RestrictedDependencyAnalyzer, DefaultVerifier>
{
    public AnalyzerHarness(bool enabled = true, string repoRoot = SampleProjectFixture.RepoRoot, string? seedTypes = null)
    {
        ReferenceAssemblies = ReferenceAssemblies.Net.Net100;
        TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(typeof(IServiceCollection).Assembly.Location));
        TestState.Sources.Add(("/repo/src/Core/RestrictedDependencyAttributes.g.cs", AttributeConstants.Text));
        var seed = seedTypes is null ? string.Empty : $"{AnalyzerConfigConstants.SeedTypes} = {seedTypes}\n";
        TestState.AnalyzerConfigFiles.Add(("/.globalconfig",
            $"is_global = true\n{AnalyzerConfigConstants.Analysis} = {(enabled ? "true" : "false")}\n{AnalyzerConfigConstants.RepositoryRoot} = {repoRoot}\n{seed}"));
    }

    public static AnalyzerHarness WithServiceAndBaseline(params BudgetEntry[] usages) =>
        new AnalyzerHarness().WithService().WithBaselineJson(SampleProjectFixture.Baseline(usages));

    public AnalyzerHarness WithService() => WithSource(SampleProjectFixture.ServicePath, SampleProjectFixture.Service);

    public AnalyzerHarness WithSource(string path, string source)
    {
        TestState.Sources.Add((path, source));
        return this;
    }

    public AnalyzerHarness WithConsumer(string source) => WithSource(SampleProjectFixture.ConsumerPath, source);

    public AnalyzerHarness WithBaselineJson(string json, string type = SampleProjectFixture.Type)
    {
        var path = $"/repo/baselines/{type}.json";
        TestState.AdditionalFiles.Add((path, json));
        TestState.AnalyzerConfigFiles.Add(($"/baseline.{type}.globalconfig",
            $"is_global = true\n\n[{path}]\n{AnalyzerConfigConstants.BaselineMetadata} = true\n"));
        return this;
    }

    public AnalyzerHarness WithUnmarkedAdditionalFile(string path, string content)
    {
        TestState.AdditionalFiles.Add((path, content));
        return this;
    }

    public AnalyzerHarness WithUpdateCommand(string command)
    {
        TestState.AnalyzerConfigFiles.Add(("/update-command.globalconfig",
            $"is_global = true\n{AnalyzerConfigConstants.UpdateCommand} = {command}\n"));
        return this;
    }

    public AnalyzerHarness WithAnalyzerConfig(string path, string content)
    {
        TestState.AnalyzerConfigFiles.Add((path, content));
        return this;
    }

    public AnalyzerHarness Expect(DiagnosticResult result)
    {
        ExpectedDiagnostics.Add(result);
        return this;
    }

    public Task RunAsync() => RunAsync(TestContext.Current.CancellationToken);
}
