using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.IntegrationTests;

public class SdkTests
{
    [Fact]
    public void AnalyzerDiagnosticIsEmitted_WhenUsingAddSingletonInsteadOfTryAdd()
    {
        ProjectCreator.Templates.SdkProject(
            out var result,
            out var buildOutput,
            additional: """
                builder.Services.AddSingleton<System.IDisposable, System.IO.MemoryStream>();
                """
        );

        Assert.True(result, buildOutput.GetConsoleLog());
        Assert.Contains(buildOutput.WarningEvents, w => w.Code == "BW0003");
    }

    [Fact]
    public void NoOverridingProperties_CanCompile()
    {
        IEnumerable<(string Feature, bool DefaultValue)> featuresAndDefaults = [
            ("TELEMETRY", true),
            ("FEATURES", true),
            ("AUTHENTICATION", true),
            ("CACHING", false),
            ("WEB_ESSENTIALS", true),
            ("ENVIRONMENT", true),
        ];

        using var project = new TempDotNetProject();
        project.WithDefaultProgramCs();

        var result = project.Build();
        Assert.True(result.Succeeded, result.GetConsoleLog());

        foreach (var (feature, expectedDefault) in featuresAndDefaults)
        {
            Assert.Equal(expectedDefault, project.HasConstant($"BIT_INCLUDE_{feature}"));
        }
    }

    [Fact]
    public void LibraryProject_DefaultsEntryPointFeaturesOff()
    {
        using var project = new TempDotNetProject("Microsoft.NET.Sdk");

        foreach (var feature in new[] { "TELEMETRY", "AUTHENTICATION", "WEB_ESSENTIALS" })
        {
            Assert.False(project.HasConstant($"BIT_INCLUDE_{feature}"));
        }

        Assert.True(project.HasConstant("BIT_INCLUDE_FEATURES"));
        Assert.True(project.HasConstant("BIT_INCLUDE_ENVIRONMENT"));
    }

    [Theory]
    [InlineData("Microsoft.NET.Sdk")]
    [InlineData("Microsoft.NET.Sdk.Web")]
    public void LightPreset_TurnsOffEveryPackage(string sdk)
    {
        using var project = new TempDotNetProject(sdk);
        project.WithProperty("BitSdkPreset", "light");

        foreach (var feature in new[] { "TELEMETRY", "FEATURES", "AUTHENTICATION", "CACHING", "WEB_ESSENTIALS", "ENVIRONMENT" })
        {
            Assert.False(project.HasConstant($"BIT_INCLUDE_{feature}"), $"BIT_INCLUDE_{feature} is defined");
        }
    }

    [Fact]
    public void UnknownPreset_Fails()
    {
        using var project = new TempDotNetProject("Microsoft.NET.Sdk");
        project.WithProperty("BitSdkPreset", "lite");

        var result = project.Build();

        Assert.False(result.Succeeded, result.GetConsoleLog());
        var error = Assert.Single(result.Errors);
        Assert.Equal("BW0029", error.Code);
        Assert.Equal(
            "BitSdkPreset is set to 'lite', which isn't a preset. Set it to light, or remove it to use the SDK's defaults.",
            error.Message);
    }

    [Fact]
    public void LightPreset_CanOptBackIntoAPackage()
    {
        using var project = new TempDotNetProject("Microsoft.NET.Sdk");
        project.WithProperty("BitSdkPreset", "light");
        project.WithProperty("BitIncludeFeatures", bool.TrueString);

        Assert.True(project.HasConstant("BIT_INCLUDE_FEATURES"));
        Assert.False(project.HasConstant("BIT_INCLUDE_ENVIRONMENT"));
    }

    [Fact]
    public void LightPreset_NetStandardProject_CanBuild()
    {
        // The shape of a source generator or analyzer project, which leaves ImplicitUsings unset.
        using var project = new TempDotNetProject("Microsoft.NET.Sdk");
        project.WithProperty("BitSdkPreset", "light");
        project.WithProperty("TargetFramework", "netstandard2.0");
        project.WithProperty("ImplicitUsings", "");
        project.WithFile("Generator.cs", "public class Generator { }");

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    [Fact]
    public void LightPreset_WebProject_HasNoEntryPoint()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitSdkPreset", "light");
        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.False(result.Succeeded, result.GetConsoleLog());
        Assert.Contains(result.Errors, error => error.Code == "CS1061" && error.Message.Contains("'UseBitwardenSdk'"));
    }

    [Fact]
    public void ImplicitUsingsNotSet_StaysUnset()
    {
        using var project = new TempDotNetProject("Microsoft.NET.Sdk");
        project.WithProperty("ImplicitUsings", "");

        Assert.Null(project.GetProperty("ImplicitUsings"));
    }

    [Fact]
    public void ImplicitUsingsDisabled_StaysDisabled()
    {
        using var project = new TempDotNetProject("Microsoft.NET.Sdk");
        project.WithProperty("ImplicitUsings", "disable");

        Assert.Equal("disable", project.GetProperty("ImplicitUsings"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EntryPoint_CompilesWithoutImplicitUsings(bool everyFeatureOn)
    {
        using var project = new TempDotNetProject();
        project.WithProperty("ImplicitUsings", "disable");
        if (everyFeatureOn)
        {
            project.WithProperty("BitIncludeCaching", bool.TrueString);
            project.WithProperty("BitAspireIntegration", "enabled");
        }

        project.WithFile("Program.cs", """
            using Microsoft.AspNetCore.Builder;
            using Microsoft.Extensions.Hosting;

            var builder = WebApplication.CreateBuilder(args);
            builder.UseBitwardenSdk();
            var app = builder.Build();
            app.Run();
            """);

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    [Fact]
    public void LightPreset_ReportsSdkAnalyzerDiagnostics()
    {
        using var project = CreateProjectRegisteringASingleton();
        project.WithProperty("BitSdkPreset", "light");

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
        var warning = Assert.Single(result.Warnings, warning => warning.Code == "BW0003");
        Assert.Equal("Should use TryAddSingleton overload instead", warning.Message);
    }

    [Fact]
    public void DefaultPreset_DoesNotReportSdkAnalyzerDiagnostics()
    {
        using var project = CreateProjectRegisteringASingleton();

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.DoesNotContain(result.Warnings, warning => warning.Code == "BW0003");
    }

    [Fact]
    public void DefaultPreset_WithAnalyzersOn_ReportsSdkAnalyzerDiagnostics()
    {
        using var project = CreateProjectRegisteringASingleton();
        project.WithProperty("BitIncludeAnalyzers", bool.TrueString);

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.Contains(result.Warnings, warning => warning.Code == "BW0003");
    }

    [Fact]
    public void ShouldBuildWithNoWarningsIfProjectHasNullableDisabled()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("Nullable", "disable");
        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.Empty(result.WarningEvents);
    }

    [Fact]
    public void ShouldBuildWithNoDocsWarnings()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("TreatWarningsAsErrors", "true");
        project.WithProperty("GenerateDocumentationFile", "true");
        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.Empty(result.Errors);
    }

    [Fact]
    public void TelemetryTurnedOff_CanCompile()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeTelemetry", bool.FalseString);
        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    [Fact]
    public void FeaturesTurnedOff_CanCompile()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeFeatures", bool.FalseString);
        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    [Fact]
    public void FeaturesTurnedOff_CanNotUseFeatureService()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeFeatures", bool.FalseString);
        project.WithDefaultProgramCs("""
            app.MapGet("/test", (Bitwarden.Server.Sdk.Features.IFeatureService featureService) => featureService.GetAll());
            """);

        var result = project.Build();

        Assert.False(result.Succeeded, result.GetConsoleLog());

        // error CS0234: The type or namespace name 'Features' does not exist in the namespace 'Bitwarden.Server.Sdk' (are you missing an assembly reference?)
        Assert.Contains(result.ErrorEvents, e => e.Code == "CS0234");
    }

    [Fact]
    public void FeaturesTurnedOn_CanUseFeatureService()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeFeatures", bool.TrueString);
        project.WithDefaultProgramCs("""
            app.MapGet("/test", (Bitwarden.Server.Sdk.Features.IFeatureService featureService) => featureService.GetAll());
            """);

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    [Fact]
    public void CachingTurnedOn_CanUseFusionCache()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeCaching", bool.TrueString);
        project.WithDefaultProgramCs("""
            app.MapGet("/test", ([FromKeyedServices("Test")]  ZiggyCreatures.Caching.Fusion.IFusionCache cache) => cache.GetOrSetAsync("Key", true));
            """);

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    [Fact]
    public void AuthenticationTurnedOff_CanCompile()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeAuthentication", bool.FalseString);
        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    [Fact]
    public void EnvironmentTurnedOff_CanCompile()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeEnvironment", bool.FalseString);
        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    [Fact]
    public void EnvironmentTurnedOff_CanNotUseIBitwardenEnvironment()
    {
        // Features and WebEssentials both transitively depend on Bitwarden.Server.Sdk.Environment,
        // so all three must be disabled to truly remove the type from the compilation.
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeEnvironment", bool.FalseString);
        project.WithProperty("BitIncludeFeatures", bool.FalseString);
        project.WithProperty("BitIncludeWebEssentials", bool.FalseString);
        project.WithDefaultProgramCs("""
            app.MapGet("/test", (Bitwarden.Server.Sdk.Environment.IBitwardenEnvironment env) => env.Version);
            """);

        var result = project.Build();

        Assert.False(result.Succeeded, result.GetConsoleLog());

        // error CS0234: The type or namespace name 'Environment' does not exist in the namespace 'Bitwarden.Server.Sdk' (are you missing an assembly reference?)
        Assert.Contains(result.ErrorEvents, e => e.Code == "CS0234");
    }

    [Theory]
    [InlineData("BitIncludeFeatures")]
    [InlineData("BitIncludeWebEssentials")]
    public void EnvironmentTurnedOff_WithDependentPackageOn_WarnsAboutIncompatibility(string dependentPackage)
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeEnvironment", bool.FalseString);
        project.WithProperty(dependentPackage, bool.TrueString);
        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
        var warning = Assert.Single(result.WarningEvents, w => w.Code == "BW0004");
        Assert.Contains("BitIncludeEnvironment", warning.Message);
    }

    [Fact]
    public void EnvironmentTurnedOn_CanUseIBitwardenEnvironment()
    {
        using var project = new TempDotNetProject();
        project.WithProperty("BitIncludeEnvironment", bool.TrueString);
        project.WithDefaultProgramCs("""
            app.MapGet("/test", (Bitwarden.Server.Sdk.Environment.IBitwardenEnvironment env) => env.Version);
            """);

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    public static TheoryData<string> PossibleVariantData()
    {
        var variations = new Dictionary<string, string[]>
        {
            { "BitIncludeTelemetry", ["true", "false"] },
            { "BitIncludeFeatures", ["true", "false"] },
            { "BitIncludeAuthentication", ["true", "false"] },
            { "BitIncludeCaching", ["true", "false"] },
            { "BitAspireIntegration", ["enabled", "disabled"] },
            { "BitIncludeWebEssentials", ["true", "false"] },
            { "BitIncludeEnvironment", ["true", "false"] },
        };

        var keys = variations.Keys.ToArray();
        var theory = new TheoryData<string>();

        // Generate the cartesian product of all possible values for each property
        IEnumerable<IEnumerable<string>> seed = [[]];
        var combinations = variations.Values.Aggregate(seed, (acc, values) =>
            from prev in acc
            from value in values
            select prev.Append(value));

        foreach (var combination in combinations)
        {
            var variant = keys.Zip(combination).ToDictionary(kv => kv.First, kv => kv.Second);

            // TODO: When there are variants that need to be skipped do so here but still add
            // a row with a skip message
            theory.Add(Serialize(variant));
        }

        return theory;

        // We serialize it into a simple string so that it can be easily viewed in test explorer
        static string Serialize(Dictionary<string, string> properties) =>
            string.Join(',', properties.Select(p => $"{p.Key}={p.Value}"));
    }

    [Theory, MemberData(nameof(PossibleVariantData))]
    public void AllVariants_Work(string featureSets)
    {
        // Deserialize from simple string into dictionary
        var properties = featureSets.Split(",")
            .Select(featureSet =>
            {
                var split = featureSet.Split("=");
                Debug.Assert(split.Length == 2, "Invalid format");
                return new KeyValuePair<string, string>(split[0], split[1]);
            })
            .ToDictionary();

        using var project = new TempDotNetProject();
        foreach (var property in properties)
        {
            project.WithProperty(property.Key, property.Value);
        }

        project.WithDefaultProgramCs();

        var result = project.Build();

        Assert.True(result.Succeeded, result.GetConsoleLog());
    }

    // A web project whose only BW0003 trigger is one AddSingleton call.
    private static TempDotNetProject CreateProjectRegisteringASingleton()
    {
        var project = new TempDotNetProject();
        project.WithFile("Program.cs", """
            var builder = WebApplication.CreateBuilder(args);
            builder.Services.AddSingleton(new object());
            builder.Build().Run();
            """);
        return project;
    }
}

internal class XUnitLoggerProvider : ILoggerProvider
{
    private class XUnitLogger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (TestContext.Current.TestOutputHelper == null)
            {
                return;
            }

            TestContext.Current.TestOutputHelper.WriteLine($"[{category}]: {formatter(state, exception)}");
        }
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new XUnitLogger(categoryName);
    }

    public void Dispose() { }
}
