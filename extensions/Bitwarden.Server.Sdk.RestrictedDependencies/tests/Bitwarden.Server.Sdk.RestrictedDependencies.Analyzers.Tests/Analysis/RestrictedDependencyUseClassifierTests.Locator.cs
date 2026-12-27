using System.Diagnostics.CodeAnalysis;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Analysis;

public partial class RestrictedDependencyUseClassifierTests
{
    [Theory]
    [InlineData("provider.GetRequiredService<IUserService>()")]
    [InlineData("provider.GetService<IUserService>()")]
    [InlineData("provider.GetService(typeof(IUserService))")]
    [InlineData("ActivatorUtilities.GetServiceOrCreateInstance<IUserService>(provider)")]
    [InlineData("context.RequestServices.GetRequiredService<IUserService>()")]
    public async Task ServiceLocatorForms_NotBaselined_ReportsLocator([StringSyntax("C#-test")] string resolution)
    {
        await AnalyzerHarness.WithServiceAndBaseline()
            .WithConsumer($$"""
                using System;
                using Microsoft.Extensions.DependencyInjection;
                using Test;

                namespace Test;

                public class RequestContext
                {
                    public IServiceProvider RequestServices { get; } = null!;
                }

                public class Consumer
                {
                    public object? Resolve(IServiceProvider provider, RequestContext context)
                    {
                        return {|BW0007:{{resolution}}|};
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task BaselinedServiceLocator_ReportsNoLocator_ButTheReturnTypeStillEscapes()
    {
        await AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Locator, SampleProjectFixture.ConsumerSite))
            .WithConsumer("""
                using System;
                using Microsoft.Extensions.DependencyInjection;
                using Test;

                namespace Test;

                public class Consumer
                {
                    public IUserService {|#0:Resolve|}(IServiceProvider provider)
                    {
                        return provider.GetRequiredService<IUserService>();
                    }
                }
                """)
            .Expect(new Microsoft.CodeAnalysis.Testing.DiagnosticResult(DiagnosticDescriptors.Escape)
                .WithLocation(0)
                .WithArguments("IUserService", "PM-1", "Resolve", "unowned"))
            .RunAsync();
    }

    [Fact]
    public async Task LocatorNamedMethod_OnAnUnrelatedReceiver_ReportsNothing()
    {
        await AnalyzerHarness.WithServiceAndBaseline()
            .WithConsumer("""
                using Test;

                namespace Test;

                public static class MyOwnFactory
                {
                    public static T CreateInstance<T>() => default!;
                }

                public class Consumer
                {
                    public object? Resolve() => MyOwnFactory.CreateInstance<IUserService>();
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task ServiceLocator_ForUnrestrictedType_ReportsNothing()
    {
        await AnalyzerHarness.WithServiceAndBaseline()
            .WithConsumer("""
                using System;
                using Microsoft.Extensions.DependencyInjection;
                using Test;

                namespace Test;

                public class Consumer
                {
                    public User Resolve(IServiceProvider provider)
                    {
                        return provider.GetRequiredService<User>();
                    }
                }
                """)
            .RunAsync();
    }
}
