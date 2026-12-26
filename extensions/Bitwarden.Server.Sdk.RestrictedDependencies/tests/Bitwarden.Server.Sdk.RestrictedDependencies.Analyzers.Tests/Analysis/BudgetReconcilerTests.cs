using Microsoft.CodeAnalysis.Testing;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Analysis;

public class BudgetReconcilerTests
{
    private const string DefaultUpdateInstruction = "regenerate the committed baselines";

    private const string OtherConsumerSite = "T:Test.OtherConsumer";

    private const string DecoratorSite = "T:Test.Decorator";

    [Fact]
    public async Task BudgetIsPerType_OneTypeCannotSpendAnothersAllowance()
    {
        // Site is part of the key BudgetFor filters on. Dropping it would pool both rows into a
        // budget of two for the whole restricted type and let a use move between types unreported.
        await AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.Site(DependencyUsageType.Injection, OtherConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, SampleProjectFixture.ConsumerSite, count: 1),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, OtherConsumerSite, count: 1))
            .WithConsumer(SampleProjectFixture.ConsumerWithOpenBody + """
                    public async Task Run(User user)
                    {
                        await _userService.CanAccessPremium(user);
                        await {|BW0006:_userService.CanAccessPremium(user)|};
                    }
                }

                public class OtherConsumer
                {
                    private readonly IUserService _userService;

                    public OtherConsumer(IUserService userService)
                    {
                        _userService = userService;
                    }

                    public async Task Other(User user)
                    {
                        await _userService.CanAccessPremium(user);
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task GatedMember_OverBaselineCount_ReportsOnlyTheExcessUse()
    {
        await AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, SampleProjectFixture.ConsumerSite, count: 1))
            .WithConsumer(SampleProjectFixture.ConsumerWithOpenBody + """
                    public async Task Run(User user)
                    {
                        await _userService.CanAccessPremium(user);
                        await {|BW0006:_userService.CanAccessPremium(user)|};
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task GatedMember_WithinBaselineCount_ReportsNothing()
    {
        await AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, SampleProjectFixture.ConsumerSite, count: 2))
            .WithConsumer(SampleProjectFixture.ConsumerWithOpenBody + """
                    public async Task Run(User user)
                    {
                        await _userService.CanAccessPremium(user);
                        await _userService.CanAccessPremium(user);
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task SurplusUse_SharingItsKey_NamesItsOwnSubject()
    {
        // Escape is keyed by the containing type, so a decorator's return type and parameter
        // share one key. The surplus is the parameter, and the message must name it rather than
        // whichever use opened the record.
        await AnalyzerHarness.WithServiceAndBaseline(SampleProjectFixture.Site(DependencyUsageType.Escape, DecoratorSite))
            .WithConsumer("""
                using Test;

                namespace Test;

                public class Decorator
                {
                    public IUserService Wrap(IUserService {|#0:inner|}) => inner;
                }
                """)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.Escape)
                .WithLocation(0)
                .WithArguments("IUserService", "PM-1", "inner", "unowned"))
            .RunAsync();
    }

    [Fact]
    public async Task StaleEntry_SiteNoLongerExists_ReportsWithoutLocation()
    {
        await AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.Site(DependencyUsageType.Injection, "T:Test.Gone"))
            .WithConsumer(SampleProjectFixture.MinimalConsumer)
            .Expect(new DiagnosticResult(DiagnosticDescriptors.StaleBaseline)
                .WithArguments(SampleProjectFixture.Type, 1, "injection use", "T:Test.Gone", SampleProjectFixture.Project, 0, DefaultUpdateInstruction))
            .RunAsync();
    }

    [Fact]
    public async Task StaleEntry_CountHigherThanCode_ReportsAtTheSite()
    {
        await AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, SampleProjectFixture.ConsumerSite, count: 2))
            .WithConsumer(SampleProjectFixture.MinimalConsumer.Replace("public class Consumer", "public class {|#0:Consumer|}"))
            .Expect(new DiagnosticResult(DiagnosticDescriptors.StaleBaseline)
                .WithLocation(0)
                .WithArguments(SampleProjectFixture.Type, 2, $"use(s) of '{SampleProjectFixture.GatedMember}'", SampleProjectFixture.ConsumerSite, SampleProjectFixture.Project, 1, DefaultUpdateInstruction))
            .RunAsync();
    }

    [Fact]
    public async Task GatedMember_SignatureChanged_ReportsUseAndStaleRow()
    {
        await new AnalyzerHarness()
            .WithSource(SampleProjectFixture.ServicePath, SampleProjectFixture.ServiceWithoutSeal
                .Replace("Task<bool> CanAccessPremium(User user);", "Task<bool> CanAccessPremium(User user, bool strict = false);")
                .Replace("public Task<bool> CanAccessPremium(User user) =>", "public Task<bool> CanAccessPremium(User user, bool strict = false) =>"))
            .WithBaselineJson(SampleProjectFixture.Baseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, SampleProjectFixture.ConsumerSite)))
            .WithConsumer(SampleProjectFixture.MinimalConsumer
                .Replace("public class Consumer", "public class {|#0:Consumer|}")
                .Replace("=> _userService.CanAccessPremium(user);", "=> {|BW0006:_userService.CanAccessPremium(user)|};"))
            .Expect(new DiagnosticResult(DiagnosticDescriptors.StaleBaseline)
                .WithLocation(0)
                .WithArguments(SampleProjectFixture.Type, 1, $"use(s) of '{SampleProjectFixture.GatedMember}'", SampleProjectFixture.ConsumerSite, SampleProjectFixture.Project, 0, DefaultUpdateInstruction))
            .RunAsync();
    }

    [Fact]
    public async Task StaleEntry_ForTrackedOnlyMember_IsNotReported()
    {
        await AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.GatedMember, SampleProjectFixture.ConsumerSite),
                SampleProjectFixture.MemberSite(SampleProjectFixture.TrackedOnlyMember, SampleProjectFixture.ConsumerSite, count: 5))
            .WithConsumer(SampleProjectFixture.MinimalConsumer)
            .RunAsync();
    }
}
