using System.Reflection;
using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class BulkChecksTests
{
    private static readonly QueryCollection NoQuery = new();

    public static TheoryData<string> EveryStandardOperation =>
        [.. typeof(EveryOperation).GetMethods(BindingFlags.Public | BindingFlags.Static).Select(method => method.Name)];

    [Fact]
    public void Check_NoArgument_NotRefused()
    {
        BulkChecks.Check(null, Atomicity.AllOrNothing, Targeting.Either, NoQuery);
    }

    [Fact]
    public void Check_NotABulkDocument_NotRefused()
    {
        BulkChecks.Check("anything", Atomicity.AllOrNothing, Targeting.Ids, Atomic("maybe"));
        BulkChecks.Check(new List<string>(), Atomicity.AllOrNothing, Targeting.Ids, Atomic("maybe"));
    }

    [Fact]
    public void Check_IdsAndFilter_RefusedAsAmbiguous()
    {
        var actual = Refused(new BulkDelete<Item> { Ids = ["a"], Filter = Filter("name") }, Targeting.Either);

        Assert.Equal("Name the resources with 'ids' or describe them with 'filter', not both. They differ in what happens to a resource that is not there, so a request carrying both has not said which answer it wants.", actual.Message);
        Assert.Equal("/ids", actual.Pointer);
    }

    [Theory]
    [InlineData(Targeting.Ids, "Name the resources to act on with 'ids'.")]
    [InlineData(Targeting.Filter, "Describe the resources to act on with 'filter'.")]
    [InlineData(Targeting.Either, "Name the resources with 'ids' or describe them with 'filter'.")]
    public void Check_NeitherIdsNorFilter_RefusedSayingWhatIsAccepted(Targeting targeting, string expected)
    {
        var actual = Refused(new BulkDelete<Item>(), targeting);

        Assert.Equal(expected, actual.Message);
        Assert.Equal("/ids", actual.Pointer);
    }

    [Fact]
    public void Check_IdsWhereOnlyAFilterIsAccepted_Refused()
    {
        var actual = Refused(new BulkAction<Item> { Ids = ["a"] }, Targeting.Filter);

        Assert.Equal("This operation does not accept 'ids'. Describe the resources with 'filter'.", actual.Message);
        Assert.Equal("/ids", actual.Pointer);
    }

    [Fact]
    public void Check_FilterWhereOnlyIdsAreAccepted_Refused()
    {
        var actual = Refused(Update(filter: Filter("name")), Targeting.Ids);

        Assert.Equal("This operation does not accept 'filter'. Name the resources with 'ids'.", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    [Fact]
    public void Check_FilterOnAFieldNotFilterable_Refused()
    {
        var actual = Refused(Update(filter: Filter("secret")), Targeting.Either);

        Assert.Equal("The filter names a field this resource may not be filtered on. The fields available are 'name'.", actual.Message);
        Assert.Equal("/filter", actual.Pointer);
    }

    [Fact]
    public void Check_FilterOnAFilterableField_Allowed()
    {
        var request = Update(filter: Filter("name"));

        BulkChecks.Check(request, Atomicity.AllOrNothing, Targeting.Either, NoQuery);

        Assert.Equal(Atomicity.AllOrNothing, request.Atomicity);
    }

    [Fact]
    public void Check_SearchOnAFieldNotFilterable_Refused()
    {
        var actual = Refused(new Search<Item> { Filter = Filter("secret") }, Targeting.Ids);

        Assert.Equal("/filter", actual.Pointer);
    }

    [Fact]
    public void Check_Search_NoTargetingToCheck()
    {
        BulkChecks.Check(new Search<Item> { Filter = Filter("name") }, Atomicity.AllOrNothing, Targeting.Ids, NoQuery);
    }

    [Fact]
    public void Check_CreateAndReplace_NoTargetingToCheck()
    {
        var create = new BulkCreate<Item> { Data = [new Item()] };
        var replace = new BulkReplace<Item> { Data = [new Item { Id = "a" }] };

        BulkChecks.Check(create, Atomicity.BestEffort, Targeting.Ids, Atomic("false"));
        BulkChecks.Check(replace, Atomicity.BestEffort, Targeting.Ids, Atomic("false"));

        Assert.Equal(Atomicity.BestEffort, create.Atomicity);
        Assert.Equal(Atomicity.BestEffort, replace.Atomicity);
    }

    [Theory]
    [InlineData(Atomicity.AllOrNothing, Atomicity.AllOrNothing)]
    [InlineData(Atomicity.AllOrNothing | Atomicity.BestEffort, Atomicity.AllOrNothing)]
    [InlineData(Atomicity.BestEffort, Atomicity.BestEffort)]
    public void Check_AtomicAbsent_TheSafestModeOffered(Atomicity supports, Atomicity expected)
    {
        var request = new BulkDelete<Item> { Ids = ["a"] };

        BulkChecks.Check(request, supports, Targeting.Either, NoQuery);

        Assert.Equal(expected, request.Atomicity);
    }

    [Theory]
    [InlineData("true", Atomicity.AllOrNothing)]
    [InlineData("false", Atomicity.BestEffort)]
    [InlineData("False", Atomicity.BestEffort)]
    public void Check_AtomicOffered_Granted(string atomic, Atomicity expected)
    {
        var request = new BulkDelete<Item> { Ids = ["a"] };

        BulkChecks.Check(request, Atomicity.AllOrNothing | Atomicity.BestEffort, Targeting.Either, Atomic(atomic));

        Assert.Equal(expected, request.Atomicity);
    }

    [Fact]
    public void Check_BestEffortNotOffered_Refused()
    {
        var actual = Assert.Throws<InvalidQueryException>(() => BulkChecks.Check(
            new BulkDelete<Item> { Ids = ["a"] }, Atomicity.AllOrNothing, Targeting.Either, Atomic("false")));

        var error = Assert.Single(actual.Errors);
        Assert.Equal("The 'atomic' parameter must be 'true' on this operation, which is all-or-nothing, not 'false'.", error.Detail);
        Assert.Equal("atomic", error.Source!.Parameter);
    }

    [Fact]
    public void Check_AllOrNothingNotOffered_Refused()
    {
        var actual = Assert.Throws<InvalidQueryException>(() => BulkChecks.Check(
            new BulkDelete<Item> { Ids = ["a"] }, Atomicity.BestEffort, Targeting.Either, Atomic("true")));

        var error = Assert.Single(actual.Errors);
        Assert.Equal("The 'atomic' parameter must be 'false' on this operation, which is best-effort, not 'true'.", error.Detail);
        Assert.Equal("atomic", error.Source!.Parameter);
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("")]
    [InlineData(" true")]
    [InlineData("true,false")]
    [InlineData("1")]
    public void Check_AtomicNotABoolean_RefusedQuotingItOnlyInTheDetail(string atomic)
    {
        var actual = Assert.Throws<InvalidQueryException>(() => BulkChecks.Check(
            new BulkDelete<Item> { Ids = ["a"] }, Atomicity.AllOrNothing | Atomicity.BestEffort, Targeting.Either, Atomic(atomic)));

        Assert.Equal("The 'atomic' parameter must be 'true' for all-or-nothing or 'false' for best-effort.", actual.Message);
        var error = Assert.Single(actual.Errors);
        Assert.Equal("422", error.Status);
        Assert.Equal(ErrorCodes.InvalidValue, error.Code);
        Assert.Equal($"The 'atomic' parameter must be 'true' for all-or-nothing or 'false' for best-effort, not '{atomic}'.", error.Detail);
        Assert.Equal("atomic", error.Source!.Parameter);
    }

    [Fact]
    public void Check_BodyForEachResourceWithIds_Allowed()
    {
        var request = new BulkAction<Item, string> { Ids = ["a", "b"], Data = new BulkInput<string> { Each = ["x", "y"] } };

        BulkChecks.Check(request, Atomicity.AllOrNothing, Targeting.Either, NoQuery);
    }

    [Fact]
    public void Check_AsManyResourcesAsTheLimit_Allowed()
    {
        BulkChecks.Check(new BulkDelete<Item> { Ids = Ids(1000) }, Atomicity.AllOrNothing, Targeting.Either, NoQuery);
        BulkChecks.Check(new BulkCreate<Item> { Data = Items(1000) }, Atomicity.AllOrNothing, Targeting.Either, NoQuery);
        BulkChecks.Check(new BulkReplace<Item> { Data = Items(1000) }, Atomicity.AllOrNothing, Targeting.Either, NoQuery);
    }

    public static TheoryData<object, string> OneTooMany() => new()
    {
        { new BulkDelete<Item> { Ids = Ids(1001) }, "/ids" },
        { new BulkCreate<Item> { Data = Items(1001) }, "/data" },
        { new BulkReplace<Item> { Data = Items(1001) }, "/data" },
    };

    [Theory]
    [MemberData(nameof(OneTooMany))]
    public void Check_OneResourceMoreThanTheLimit_Refused(object request, string pointer)
    {
        var actual = Refused(request, Targeting.Either);

        Assert.Equal("A bulk request may name or carry at most 1000 resources.", actual.Message);
        Assert.Equal(pointer, actual.Pointer);
    }

    [Fact]
    public void Check_BodyForEachResourceWithAFilter_Refused()
    {
        var actual = Refused(
            new BulkAction<Item, string> { Filter = Filter("name"), Data = new BulkInput<string> { Each = ["x"] } },
            Targeting.Either);

        Assert.Equal("A body for each resource goes with 'ids'. A filter names a set this service works out, so there is no order for the bodies to follow.", actual.Message);
        Assert.Equal("/data", actual.Pointer);
    }

    [Fact]
    public void Check_BodiesAndIdsDiffering_RefusedCountingBoth()
    {
        var actual = Refused(
            new BulkAction<Item, string> { Ids = ["a", "b", "c"], Data = new BulkInput<string> { Each = ["x"] } },
            Targeting.Either);

        Assert.Equal("3 resources were named and 1 bodies were sent. Each body is for the resource in the same position, so there must be one of each.", actual.Message);
        Assert.Equal("/data", actual.Pointer);
    }

    [Fact]
    public void Check_OneBodyForEveryResourceOrNone_Allowed()
    {
        BulkChecks.Check(
            new BulkAction<Item, string> { Filter = Filter("name"), Data = new BulkInput<string> { Every = "x" } },
            Atomicity.AllOrNothing,
            Targeting.Either,
            NoQuery);
        BulkChecks.Check(new BulkAction<Item, string> { Ids = ["a"] }, Atomicity.AllOrNothing, Targeting.Either, NoQuery);
    }

    public static TheoryData<object, Targeting> BulkAttributes() => new()
    {
        { new StandardBulkActionAttribute("api/v1/items", "confirm") { Supports = Atomicity.BestEffort, Targeting = Targeting.Ids }, Targeting.Ids },
        { new StandardBulkUpdateAttribute("api/v1/items") { Supports = Atomicity.BestEffort, Targeting = Targeting.Filter }, Targeting.Filter },
        { new StandardBulkDeleteAttribute("api/v1/items") { Supports = Atomicity.BestEffort, Targeting = Targeting.Ids }, Targeting.Ids },
        { new StandardBulkCreateAttribute("api/v1/items") { Supports = Atomicity.BestEffort }, Targeting.Either },
        { new StandardBulkReplaceAttribute("api/v1/items") { Supports = Atomicity.BestEffort }, Targeting.Either },
    };

    [Theory]
    [MemberData(nameof(BulkAttributes))]
    public void Declared_BulkAttribute_ItsModesAndTargeting(object attribute, Targeting targeting)
    {
        Assert.Equal((Atomicity.BestEffort, targeting), BulkChecks.Declared(["other", attribute]));
    }

    [Fact]
    public void Declared_NoBulkAttribute_AllOrNothingTargetedEitherWay()
    {
        Assert.Equal((Atomicity.AllOrNothing, Targeting.Either), BulkChecks.Declared([new StandardCreateAttribute(), "other"]));
    }

    // An expression neither the startup check refuses nor the filter checks would reach the handler unchecked.
    [Theory]
    [MemberData(nameof(EveryStandardOperation))]
    public async Task ChecksFilter_EveryStandardOperation_TheStartupCheckAndTheFilterAgree(string handler)
    {
        var method = typeof(EveryOperation).GetMethod(handler)!;
        var problems = new List<string>();
        StandardEndpointCheck.Unchecked(method, standardized: true, problems);

        var filter = StandardEndpointFilter.Create(
            new EndpointFilterFactoryContext { MethodInfo = method, ApplicationServices = new ServiceCollection().BuildServiceProvider() },
            _ => ValueTask.FromResult<object?>(null));
        var request = new BulkDelete<Item> { Filter = Filter("secret") };
        var refused = await Record.ExceptionAsync(
            async () => await filter(new DefaultEndpointFilterInvocationContext(new DefaultHttpContext(), request)));

        Assert.Equal(problems.Count == 0, refused is InvalidRequestException);
        Assert.Equal(problems.Count == 0, BulkChecks.ChecksFilter(Operation(method)));
    }

    [Fact]
    public void ChecksFilter_EveryStandardOperation_HasAHandlerInEveryOperation()
    {
        var operations = typeof(IStandardOperation).Assembly.GetTypes()
            .Where(type => typeof(IStandardOperation).IsAssignableFrom(type) && !type.IsAbstract && !type.IsInterface)
            .OrderBy(type => type.Name);
        var covered = typeof(EveryOperation).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(method => Operation(method).GetType())
            .OrderBy(type => type.Name);

        Assert.Equal(operations, covered);
    }

    private static IStandardOperation Operation(MethodInfo method) =>
        method.GetCustomAttributes(inherit: true).OfType<IStandardOperation>().Single();

    private static InvalidRequestException Refused(
        object request,
        Targeting targeting) =>
        Assert.Throws<InvalidRequestException>(() => BulkChecks.Check(request, Atomicity.AllOrNothing, targeting, NoQuery));

    private static QueryCollection Atomic(string value) =>
        new(new Dictionary<string, StringValues> { ["atomic"] = value });

    private static BulkUpdate<Item> Update(Query filter) => new()
    {
        Filter = filter,
        Update = new Dictionary<string, JsonElement>(),
    };

    private static string[] Ids(int count) => [.. Enumerable.Range(0, count).Select(index => $"{index}")];

    private static Item[] Items(int count) => [.. Enumerable.Range(0, count).Select(_ => new Item())];

    private static Query Filter(string field)
    {
        using var document = JsonDocument.Parse($$"""{ "==": [{ "var": "{{field}}" }, "x"] }""");

        return Query.Parse(document.RootElement.Clone());
    }

    public sealed record Item : Resource
    {
        [Filterable]
        public string? Name { get; init; }

        public string? Secret { get; init; }
    }

    private static class EveryOperation
    {
        [StandardAction]
        public static string Action(BulkDelete<Item> request) => string.Empty;

        [StandardBulkAction("api/v1/items", "confirm")]
        public static string BulkAction(BulkDelete<Item> request) => string.Empty;

        [StandardBulkCreate("api/v1/items")]
        public static string BulkCreate(BulkDelete<Item> request) => string.Empty;

        [StandardBulkDelete("api/v1/items")]
        public static string BulkDelete(BulkDelete<Item> request) => string.Empty;

        [StandardBulkReplace("api/v1/items")]
        public static string BulkReplace(BulkDelete<Item> request) => string.Empty;

        [StandardBulkUpdate("api/v1/items")]
        public static string BulkUpdate(BulkDelete<Item> request) => string.Empty;

        [StandardCreate]
        public static string Create(BulkDelete<Item> request) => string.Empty;

        [StandardDelete]
        public static string Delete(BulkDelete<Item> request) => string.Empty;

        [StandardReadMany]
        public static string ReadMany(BulkDelete<Item> request) => string.Empty;

        [StandardReadOne]
        public static string ReadOne(BulkDelete<Item> request) => string.Empty;

        [StandardSearch("api/v1/items")]
        public static string Search(BulkDelete<Item> request) => string.Empty;

        [StandardUpdate]
        public static string Update(BulkDelete<Item> request) => string.Empty;
    }
}
