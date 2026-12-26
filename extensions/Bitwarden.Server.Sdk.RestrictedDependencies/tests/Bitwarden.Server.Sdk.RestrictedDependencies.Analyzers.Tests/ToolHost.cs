using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests;

internal static class ToolHost
{
    // Not AnalyzerHarness: it enables every diagnostic, so it can't set a seed list with BW0017 off.
    public static async Task<ImmutableArray<Diagnostic>> RunAsync(
        bool observe,
        bool enableObservations,
        string consumer = SampleProjectFixture.MinimalConsumer,
        string? seedTypes = null,
        string? baselineJson = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var references = await ReferenceAssemblies.Net.Net100.ResolveAsync(LanguageNames.CSharp, cancellationToken);

        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        if (enableObservations)
        {
            options = options.WithSpecificDiagnosticOptions(
                ImmutableDictionary<string, ReportDiagnostic>.Empty
                    .Add(DiagnosticDescriptors.Observation.Id, ReportDiagnostic.Info));
        }

        var compilation = CSharpCompilation.Create(
            SampleProjectFixture.Project,
            [
                Parse("/repo/src/Core/RestrictedDependencyAttributes.g.cs", AttributeConstants.Text),
                Parse(SampleProjectFixture.ServicePath, SampleProjectFixture.Service),
                Parse(SampleProjectFixture.ConsumerPath, consumer),
            ],
            references.Add(MetadataReference.CreateFromFile(typeof(IServiceCollection).Assembly.Location)),
            options);

        // A precondition of this host, not something a test asserts: analyzer results only mean
        // anything if the sample project compiled, so say so here rather than letting a caller's
        // expectations fail for an unrelated reason.
        var errors = compilation.GetDiagnostics(cancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        if (errors.Count != 0)
        {
            throw new InvalidOperationException(
                $"{nameof(ToolHost)} requires the sample project to compile, but it reported "
                + $"{errors.Count} error(s): {string.Join("; ", errors)}");
        }

        var additionalFiles = baselineJson is null
            ? ImmutableArray<AdditionalText>.Empty
            : ImmutableArray.Create<AdditionalText>(new BaselineFile($"/repo/baselines/{SampleProjectFixture.Type}.json", baselineJson));

        var analyzerOptions = new AnalyzerOptions(additionalFiles, BaselineToolConfig(observe, seedTypes, markBaselines: baselineJson is not null));
        var withAnalyzers = new CompilationWithAnalyzers(
            compilation,
            [new RestrictedDependencyAnalyzer()],
            new CompilationWithAnalyzersOptions(analyzerOptions, onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false));

        var diagnostics = await withAnalyzers.GetAnalyzerDiagnosticsAsync(cancellationToken);

        // Roslyn turns an analyzer exception into an AD0001 row rather than throwing, which would
        // let a caller asserting a diagnostic's absence pass on a crash.
        var crashes = diagnostics.Where(d => d.Id == "AD0001").ToList();
        if (crashes.Count != 0)
        {
            throw new InvalidOperationException(
                $"{nameof(ToolHost)} requires the analyzer to run to completion, but it threw: {string.Join("; ", crashes)}");
        }

        return diagnostics;
    }

    public static List<ImmutableDictionary<string, string?>> ObservationRows(ImmutableArray<Diagnostic> diagnostics, string row) =>
    [
        .. diagnostics
            .Where(d => d.Id == DiagnosticDescriptors.Observation.Id
                && d.Properties.TryGetValue(ObservationConstants.Row, out var value) && value == row)
            .Select(d => d.Properties),
    ];

    public static ImmutableDictionary<string, string?> SingleUsageOfKind(
        IEnumerable<ImmutableDictionary<string, string?>> usages,
        string kind) =>
        Assert.Single(usages, u => u[ObservationConstants.UsageKind] == kind);

    private static SyntaxTree Parse(string path, string text) =>
        CSharpSyntaxTree.ParseText(SourceText.From(text), path: path);

    private static TestAnalyzerConfigOptionsProvider BaselineToolConfig(bool observe, string? seedTypes, bool markBaselines)
    {
        var global = new Dictionary<string, string>
        {
            [AnalyzerConfigConstants.Analysis] = "true",
            [AnalyzerConfigConstants.RepositoryRoot] = SampleProjectFixture.RepoRoot,
        };

        if (observe)
        {
            global[AnalyzerConfigConstants.SeedTypes] = seedTypes ?? SampleProjectFixture.Type;
        }

        var fileOptions = markBaselines
            ? new Dictionary<string, string> { [AnalyzerConfigConstants.BaselineMetadata] = "true" }
            : null;

        return new TestAnalyzerConfigOptionsProvider(global, fileOptions);
    }

    private sealed class BaselineFile(string path, string json) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(json);
    }
}
