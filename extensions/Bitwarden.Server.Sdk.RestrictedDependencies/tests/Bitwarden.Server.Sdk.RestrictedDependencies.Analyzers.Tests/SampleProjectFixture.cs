namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests;

internal static class SampleProjectFixture
{
    public const string RepoRoot = "/repo/";
    public const string Project = "TestProject";
    public const string Type = "Test.IUserService";
    public const string ServicePath = "/repo/src/Core/Services/IUserService.cs";
    public const string ConsumerPath = "/repo/src/Api/Consumer.cs";

    public const string GatedMember = "M:Test.IUserService.CanAccessPremium(Test.User)";
    public const string TrackedOnlyMember = "M:Test.IUserService.GetProperUserId(Test.Principal)";
    public const string ForbiddenMember = "M:Test.IUserService.GetUserName(Test.Principal)";

    public static readonly string[] DeclaredMembers = [GatedMember, TrackedOnlyMember, ForbiddenMember];

    public const string ConsumerSite = "T:Test.Consumer";

    public const string ValidException =
        """[RestrictedDependencyException(typeof(IUserService), Owner = "team-billing", Reason = "PM-12345", Expires = "2099-12-31")]""";

    public const string Service = """
        using System;
        using System.Threading.Tasks;
        using Bitwarden.Server.Sdk.RestrictedDependencies;

        namespace Test;

        public class User { }
        public class Principal { }

        [RestrictedDependency(AllowExistingUses = true, AllowNewUses = false, Tracking = "PM-1",
            SealMembers = true, AllowedPaths = new[] { "src/Core/Services/**" })]
        public interface IUserService
        {
            Task<bool> CanAccessPremium(User user);

            [RestrictedDependency(AllowExistingUses = true, AllowNewUses = true, Tracking = "L3-GS-1")]
            Guid? GetProperUserId(Principal principal);

            [RestrictedDependency(AllowExistingUses = false, AllowNewUses = false, Replacement = "IUserNameQuery")]
            string GetUserName(Principal principal);
        }

        public class UserService : IUserService
        {
            public Task<bool> CanAccessPremium(User user) => Task.FromResult(true);
            public Guid? GetProperUserId(Principal principal) => null;
            public string GetUserName(Principal principal) => string.Empty;
            public static bool IsLegacyUser(User user) => false;
        }
        """;

    public const string MinimalConsumer = """
        using System.Threading.Tasks;
        using Test;

        namespace Test;

        public class Consumer
        {
            private readonly IUserService _userService;

            public Consumer(IUserService userService)
            {
                _userService = userService;
            }

            public Task<bool> Run(User user) => _userService.CanAccessPremium(user);
        }
        """;

    public const string ConsumerWithOpenBody = """
        using System;
        using System.Threading.Tasks;
        using Test;

        namespace Test;

        public class Consumer
        {
            private readonly IUserService _userService;

            public Consumer(IUserService userService)
            {
                _userService = userService;
            }

        """;

    public static readonly string ServiceWithMarkedInterface =
        Service.Replace("public interface IUserService", "public interface {|#0:IUserService|}");

    public static readonly string ServiceWithoutSeal = Service.Replace("SealMembers = true, ", string.Empty);

    public static string Baseline(params BudgetEntry[] usages) =>
        new BudgetModel(Type, DeclaredMembers, usages).Serialize();

    public static BudgetEntry Site(DependencyUsageType kind, string site, int count = 1) =>
        new(kind, null, Project, site, count);

    public static BudgetEntry MemberSite(string member, string site, int count = 1) =>
        new(DependencyUsageType.Member, member, Project, site, count);
}
