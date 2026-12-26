using System.Diagnostics.CodeAnalysis;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests.Analysis;

public partial class RestrictedDependencyUseClassifierTests
{
    private const string BaseConsumerSite = "T:Test.BaseConsumer";

    private const string NonConstructorParameter = """
        public class Consumer
        {
            public void Run(IUserService {|BW0009:userService|})
            {
            }
        }
        """;

    private const string ReturnType = """
        public class Consumer
        {
            public IUserService {|BW0009:Run|}() => null!;
        }
        """;

    private const string DelegateType = "public delegate void UserServiceHandler(IUserService {|BW0009:userService|});";

    private const string LazyConstructorParameter = """
        public class Consumer
        {
            private readonly Lazy<IUserService> _userService;

            public Consumer(Lazy<IUserService> {|BW0009:userService|})
            {
                _userService = userService;
            }
        }
        """;

    private const string ProtectedProperty = """
        public abstract class BaseConsumer
        {
            protected IUserService {|BW0009:UserService|} { get; }

            protected BaseConsumer(IUserService userService)
            {
                UserService = userService;
            }
        }
        """;

    private const string PublicField = """
        public class Consumer
        {
            public IUserService {|BW0009:UserService|};
        }
        """;

    private const string PublicEvent = """
        public class Consumer
        {
            public event Action<IUserService> {|BW0009:Resolved|};
        }
        """;

    private const string ArrayParameter = """
        public class Consumer
        {
            public void Run(IUserService[] {|BW0009:userServices|})
            {
            }
        }
        """;

    private const string ConstrainedMethodParameter = """
        public class Consumer
        {
            public void Run<T>(T {|BW0009:userService|}) where T : IUserService
            {
            }
        }
        """;

    private const string ConstrainedTypeParameterInsideLazy = """
        public class Consumer<T> where T : IUserService
        {
            public Consumer(Lazy<T> {|BW0009:userService|})
            {
            }
        }
        """;

    private const string IndexerParameter = """
        public class Consumer
        {
            public object this[IUserService {|BW0009:service|}] => null!;
        }
        """;

    private const string ExplicitInterfaceProperty = """
        public interface IUserServiceHolder
        {
            IUserService {|BW0009:Service|} { get; }
        }

        public class Consumer : IUserServiceHolder
        {
            IUserService IUserServiceHolder.{|BW0009:Service|} => null!;
        }
        """;

    private const string ExplicitInterfaceEvent = """
        public interface IUserServiceSource
        {
            event Action<IUserService> {|BW0009:Resolved|};
        }

        public class Consumer : IUserServiceSource
        {
            event Action<IUserService> IUserServiceSource.{|BW0009:Resolved|}
            {
                add { }
                remove { }
            }
        }
        """;

    [Theory]
    [InlineData(NonConstructorParameter, null)]
    [InlineData(ReturnType, null)]
    [InlineData(DelegateType, null)]
    [InlineData(LazyConstructorParameter, null)]
    [InlineData(ProtectedProperty, BaseConsumerSite)]
    [InlineData(PublicField, null)]
    [InlineData(PublicEvent, null)]
    [InlineData(ArrayParameter, null)]
    [InlineData(ConstrainedMethodParameter, null)]
    [InlineData(ConstrainedTypeParameterInsideLazy, null)]
    [InlineData(IndexerParameter, null)]
    [InlineData(ExplicitInterfaceProperty, null)]
    [InlineData(ExplicitInterfaceEvent, null)]
    public async Task RestrictedTypeLeavingItsConsumer_ReportsEscape(
        [StringSyntax("C#-test")] string declaration,
        string? baselinedInjectionSite)
    {
        BudgetEntry[] baseline = baselinedInjectionSite is null
            ? []
            : [SampleProjectFixture.Site(DependencyUsageType.Injection, baselinedInjectionSite)];

        await AnalyzerHarness.WithServiceAndBaseline(baseline)
            .WithConsumer($$"""
                using System;
                using Test;

                namespace Test;

                {{declaration}}
                """)
            .RunAsync();
    }

    [Fact]
    public async Task PrivateBackingField_IsStorageNotEscape()
    {
        await AnalyzerHarness.WithServiceAndBaseline(SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite))
            .WithConsumer(SampleProjectFixture.ConsumerWithOpenBody + "}")
            .RunAsync();
    }

    [Fact]
    public async Task BaseConstructorPassThrough_ReportsEscapeAtArgument()
    {
        await AnalyzerHarness.WithServiceAndBaseline(
                SampleProjectFixture.Site(DependencyUsageType.Injection, BaseConsumerSite),
                SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite))
            .WithConsumer("""
                using Test;

                namespace Test;

                public abstract class BaseConsumer
                {
                    private readonly IUserService _userService;

                    protected BaseConsumer(IUserService userService)
                    {
                        _userService = userService;
                    }
                }

                public class Consumer : BaseConsumer
                {
                    public Consumer(IUserService userService) : base({|BW0009:userService|})
                    {
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task ThisConstructorChain_IsNotAnEscape()
    {
        await AnalyzerHarness.WithServiceAndBaseline(SampleProjectFixture.Site(DependencyUsageType.Injection, SampleProjectFixture.ConsumerSite, count: 2))
            .WithConsumer("""
                using Test;

                namespace Test;

                public class Consumer
                {
                    private readonly IUserService _userService;

                    public Consumer(IUserService userService) : this(userService, 0)
                    {
                    }

                    public Consumer(IUserService userService, int retries)
                    {
                        _userService = userService;
                    }
                }
                """)
            .RunAsync();
    }

    [Fact]
    public async Task SelfReferentialConstraint_Terminates()
    {
        await AnalyzerHarness.WithServiceAndBaseline()
            .WithConsumer("""
                using System;
                using Test;

                namespace Test;

                public class Consumer
                {
                    public void Run<T>(Lazy<T> value) where T : IEquatable<T>
                    {
                    }
                }
                """)
            .RunAsync();
    }
}
