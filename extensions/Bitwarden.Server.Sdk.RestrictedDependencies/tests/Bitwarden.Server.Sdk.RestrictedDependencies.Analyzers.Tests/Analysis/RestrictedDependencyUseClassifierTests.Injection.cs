using System.Diagnostics.CodeAnalysis;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Analysis;

public partial class RestrictedDependencyUseClassifierTests
{
    private const string ClassicConstructor = """
        public class Consumer
        {
            private readonly IUserService _userService;

            public Consumer(IUserService {|BW0005:userService|})
            {
                _userService = userService;
            }
        }
        """;

    private const string PrimaryConstructor = """
        public class Consumer(IUserService {|BW0005:userService|})
        {
            private readonly IUserService _userService = userService;
        }
        """;

    private const string ConstrainedPrimaryConstructor = """
        public class Consumer<T>(T {|BW0005:userService|}) where T : IUserService
        {
            private readonly T _userService = userService;
        }
        """;

    [Theory]
    [InlineData(ClassicConstructor)]
    [InlineData(PrimaryConstructor)]
    [InlineData(ConstrainedPrimaryConstructor)]
    public async Task ConstructorParameter_NotBaselined_ReportsInjection([StringSyntax("C#-test")] string consumer)
    {
        await AnalyzerHarness.WithServiceAndBaseline()
            .WithConsumer($$"""
                using Test;

                namespace Test;

                {{consumer}}
                """)
            .RunAsync();
    }

    private const string OnlyTheService = """
        public class Consumer
        {
            private readonly IUserService _userService;

            public Consumer(IUserService userService)
            {
                _userService = userService;
            }
        }
        """;

    private const string ParameterAddedAfter = """
        public class Consumer
        {
            private readonly IUserService _userService;

            public Consumer(IUserService userService, User user)
            {
                _userService = userService;
            }
        }
        """;

    private const string ParameterAddedBefore = """
        public class Consumer
        {
            private readonly IUserService _userService;

            public Consumer(User user, IUserService userService)
            {
                _userService = userService;
            }
        }
        """;

    private const string ParametersReordered = """
        public class Consumer
        {
            private readonly IUserService _userService;

            public Consumer(Principal p, IUserService userService, User u)
            {
                _userService = userService;
            }
        }
        """;

    private const string ParameterRenamed = """
        public class Consumer
        {
            private readonly IUserService _userService;

            public Consumer(IUserService users)
            {
                _userService = users;
            }
        }
        """;

    private const string PrimaryConstructorWithOtherParameters = """
        public class Consumer(User user, IUserService userService)
        {
            private readonly User _user = user;
            private readonly IUserService _userService = userService;
        }
        """;

    [Theory]
    [InlineData(OnlyTheService)]
    [InlineData(ParameterAddedAfter)]
    [InlineData(ParameterAddedBefore)]
    [InlineData(ParametersReordered)]
    [InlineData(ParameterRenamed)]
    [InlineData(PrimaryConstructorWithOtherParameters)]
    public async Task ConstructorParameter_ReshapedConstructor_ConsumesTheTypesBudget([StringSyntax("C#-test")] string consumer)
    {
        await AnalyzerHarness.WithServiceAndBaseline(SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite))
            .WithConsumer($$"""
                using Test;

                namespace Test;

                {{consumer}}
                """)
            .RunAsync();
    }

    [Fact]
    public async Task ConstructorParameter_SecondConstructorAlsoInjects_ReportsInjection()
    {
        await AnalyzerHarness.WithServiceAndBaseline(SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite))
            .WithConsumer("""
                using Test;

                namespace Test;

                public class Consumer
                {
                    private readonly IUserService _userService;

                    public Consumer(IUserService userService)
                    {
                        _userService = userService;
                    }

                    public Consumer(IUserService {|BW0005:userService|}, User user)
                    {
                        _userService = userService;
                    }
                }
                """)
            .RunAsync();
    }

    private const string HelperInjectingTheRestrictedType = """
        using Test;

        namespace Test;

        public class Helper
        {
            public Helper(IUserService userService)
            {
            }
        }
        """;

    [Theory]
    [InlineData(SampleProjectFixture.RepoRoot, SampleProjectFixture.ServicePath, "/repo/src/Core/Services/Helper.cs")]
    [InlineData(@"C:\repo\", @"C:\repo\src\Core\Services\IUserService.cs", @"C:\repo\src\Core\Services\Helper.cs")]
    public async Task ConstructorParameter_UnderAllowedPathWithEitherSeparator_ReportsNothing(string repoRoot, string servicePath, string helperPath)
    {
        await new AnalyzerHarness(repoRoot: repoRoot)
            .WithSource(servicePath, SampleProjectFixture.Service)
            .WithBaselineJson(SampleProjectFixture.Baseline())
            .WithSource(helperPath, HelperInjectingTheRestrictedType)
            .RunAsync();
    }
}
