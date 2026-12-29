using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Text;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Diagnostics;

public class DiagnosticSeverityScannerTests
{
    public enum LoweringSource
    {
        NoWarnOrWarningsNotAsErrors,

        GlobalAnalyzerConfig,

        EditorConfig,
    }

    private const string RatchetId = "BW0005";
    private const string ApiFile = "/repo/src/Api/Consumer.cs";
    private const string ApiEditorConfig = "/repo/src/Api/.editorconfig";

    [Theory]
    [InlineData(LoweringSource.NoWarnOrWarningsNotAsErrors, ReportDiagnostic.Suppress, "suppress", "compiler options (NoWarn or WarningsNotAsErrors)")]
    [InlineData(LoweringSource.NoWarnOrWarningsNotAsErrors, ReportDiagnostic.Warn, "warn", "compiler options (NoWarn or WarningsNotAsErrors)")]
    [InlineData(LoweringSource.GlobalAnalyzerConfig, ReportDiagnostic.Info, "info", "a global analyzer config")]
    [InlineData(LoweringSource.EditorConfig, ReportDiagnostic.Hidden, "hidden", "an .editorconfig applying to 'src/Api/'")]
    public void Run_ReportsWhicheverConfigurationLoweredARatchetId(
        LoweringSource source,
        ReportDiagnostic report,
        string severity,
        string expectedSource)
    {
        var diagnostic = Assert.Single(ScanCompilation(source, report, ApiFile));

        Assert.Equal(DiagnosticDescriptors.SeverityLowered.Id, diagnostic.Id);
        Assert.Equal(
            $"{RatchetId} is configured as '{severity}' by {expectedSource}; restricted dependency diagnostics must remain errors",
            diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(LoweringSource.NoWarnOrWarningsNotAsErrors)]
    [InlineData(LoweringSource.GlobalAnalyzerConfig)]
    [InlineData(LoweringSource.EditorConfig)]
    public void Run_LeavesARatchetIdConfiguredAsErrorAlone(LoweringSource source)
    {
        Assert.Empty(ScanCompilation(source, ReportDiagnostic.Error, ApiFile));
    }

    [Fact]
    public void Run_EditorConfigCoveringManyFiles_ReportsOncePerDirectory()
    {
        // One .editorconfig applies to every file under its directory, so reporting per syntax
        // tree would emit one BW0016 per file in the project.
        var diagnostics = ScanCompilation(
            LoweringSource.EditorConfig,
            ReportDiagnostic.Warn,
            "/repo/src/Api/Consumer.cs",
            "/repo/src/Api/Other.cs",
            "/repo/src/Core/Service.cs");

        Assert.Equal(
            ["an .editorconfig applying to 'src/Api/'", "an .editorconfig applying to 'src/Core/'"],
            diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture).Split(" by ")[1].Split(';')[0]));
    }

    [Fact]
    public async Task EditorConfigLoweringARatchetId_ReportsSeverityLowered()
    {
        await AnalyzerOnSampleProject()
            .WithAnalyzerConfig(ApiEditorConfig, "[*.cs]\ndotnet_diagnostic.BW0005.severity = warning\n")
            .Expect(new DiagnosticResult(DiagnosticDescriptors.SeverityLowered)
                .WithArguments("BW0005", "warn", "an .editorconfig applying to 'src/Api/'"))
            .RunAsync();
    }

    [Fact]
    public async Task ExpiryWarningMayBeLowered_WithoutSeverityLowered()
    {
        await AnalyzerOnSampleProject()
            .WithAnalyzerConfig(ApiEditorConfig, "[*.cs]\ndotnet_diagnostic.BW0011.severity = suggestion\n")
            .RunAsync();
    }

    private static AnalyzerHarness AnalyzerOnSampleProject() =>
        AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, SampleProjectFixture.ConsumerSite))
            .WithConsumer(SampleProjectFixture.MinimalConsumer);

    private static IEnumerable<Diagnostic> ScanCompilation(LoweringSource source, ReportDiagnostic report, params string[] paths)
    {
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithSyntaxTreeOptionsProvider(new FakeSyntaxTreeOptionsProvider(
                global: source == LoweringSource.GlobalAnalyzerConfig ? report : null,
                perTree: source == LoweringSource.EditorConfig ? report : null));

        if (source == LoweringSource.NoWarnOrWarningsNotAsErrors)
        {
            options = options.WithSpecificDiagnosticOptions(
                System.Collections.Immutable.ImmutableDictionary<string, ReportDiagnostic>.Empty.Add(RatchetId, report));
        }

        var compilation = CSharpCompilation.Create(
            SampleProjectFixture.Project,
            paths.Select(path => CSharpSyntaxTree.ParseText(SourceText.From(string.Empty), path: path)),
            references: null,
            options);

        return DiagnosticSeverityScanner.Run(compilation, SampleProjectFixture.RepoRoot, TestContext.Current.CancellationToken);
    }

    private sealed class FakeSyntaxTreeOptionsProvider(ReportDiagnostic? global, ReportDiagnostic? perTree) : SyntaxTreeOptionsProvider
    {
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) => GeneratedKind.Unknown;

        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = global ?? default;
            return global is not null && diagnosticId == RatchetId;
        }

        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = perTree ?? default;
            return perTree is not null && diagnosticId == RatchetId;
        }
    }
}
