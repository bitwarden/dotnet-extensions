using Microsoft.CodeAnalysis.Testing;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Diagnostics;

public class DependencyUsageDiagnosticFactoryTests
{
    [Fact]
    public async Task Injection_NamesTheConsumerTypeTrackingAndOwner()
    {
        await new AnalyzerHarness()
            .WithBaselineJson(new BudgetModel("Test.IWidget", [], []).Serialize(), "Test.IWidget")
            .WithSource("/repo/src/Core/IWidget.cs", """
                using Bitwarden.Server.Sdk.RestrictedDependencies;

                namespace Test;

                [RestrictedDependency(Tracking = "PM-9", Owner = "team-billing")]
                public interface IWidget
                {
                }
                """)
            .WithConsumer("""
                using Test;

                namespace Test;

                public class Consumer(IWidget {|#0:widget|})
                {
                    private readonly IWidget _widget = widget;
                }
                """)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.Injection)
                .WithLocation(0)
                .WithArguments("Consumer", "IWidget", "PM-9", "team-billing"))
            .RunAsync();
    }

    [Fact]
    public async Task MemberUse_NamesTheMemberTypeTrackingHintAndOwner()
    {
        await AnalyzerHarness.WithServiceAndBaseline(SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite))
            .WithConsumer(SampleProjectFixture.ConsumerWithOpenBody + """
                    public string Run(User user)
                    {
                        return {|#0:_userService.GetUserName(new Principal())|};
                    }
                }
                """)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.MemberUse)
                .WithLocation(0)
                .WithArguments("GetUserName", "IUserService", "PM-1", "every use is forbidden, use IUserNameQuery instead", "unowned"))
            .RunAsync();
    }

    [Fact]
    public async Task Locator_NamesTheTypeTrackingAndOwner()
    {
        await AnalyzerHarness.WithServiceAndBaseline()
            .WithConsumer("""
                using System;
                using Microsoft.Extensions.DependencyInjection;
                using Test;

                namespace Test;

                public class Consumer
                {
                    public object? Resolve(IServiceProvider provider) => {|#0:provider.GetRequiredService<IUserService>()|};
                }
                """)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.Locator)
                .WithLocation(0)
                .WithArguments("IUserService", "PM-1", "unowned"))
            .RunAsync();
    }

    [Fact]
    public async Task Concrete_NamesTheImplementationTypeTrackingAndOwner()
    {
        await AnalyzerHarness.WithServiceAndBaseline()
            .WithConsumer("""
                using Test;

                namespace Test;

                public class Consumer
                {
                    public bool Run(User user) => {|#0:UserService.IsLegacyUser(user)|};
                }
                """)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.Concrete)
                .WithLocation(0)
                .WithArguments("UserService", "IUserService", "PM-1", "unowned"))
            .RunAsync();
    }
}
