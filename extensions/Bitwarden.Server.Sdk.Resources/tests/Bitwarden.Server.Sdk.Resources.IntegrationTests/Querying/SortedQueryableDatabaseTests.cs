using Bitwarden.Server.Sdk.Database;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Resources.IntegrationTests.Querying;

public sealed class SortedQueryableDatabaseTests(GadgetDatabases databases)
{
    [Theory]
    [ClassData(typeof(EachSort))]
    public async Task SortedBy_Sort_ReturnsTheRowsInItsOrder(DatabaseProvider provider, string sort, int[] expected)
    {
        var bound = SortBinding.Bind(new QueryCollection(new Dictionary<string, StringValues> { ["sort"] = sort }), typeof(Gadget))!;
        await using var context = await databases.ContextAsync(provider);

        var actual = await context.Gadgets
            .SortedBy(bound, row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [ClassData(typeof(EachDatabase))]
    public async Task Page_PastTheFirst_ReturnsTheRowsOnIt(DatabaseProvider provider)
    {
        await using var context = await databases.ContextAsync(provider);

        var actual = await context.Gadgets
            .SortedBy(Sort.Default<Gadget>(), row => row.Id)
            .Page(new Page(new PageNumber(2), new PageSize(2)))
            .Select(row => row.Id)
            .ToArrayAsync(TestContext.Current.CancellationToken);

        Assert.Equal([2], actual);
    }

    public sealed class EachSort : TheoryData<DatabaseProvider, string, int[]>
    {
        public EachSort()
        {
            AddForEachDatabase("name", [1, 3, 2]);
            AddForEachDatabase("-name", [2, 3, 1]);
            AddForEachDatabase("-count", [3, 2, 1]);
            AddForEachDatabase("active,-count", [2, 3, 1]);
            AddForEachDatabase("shade,-count", [3, 1, 2]);
            AddForEachDatabase("-owner", [3, 2, 1]);
            AddForEachDatabase("-seen", [3, 2, 1]);
            AddForEachDatabase("-stored", [3, 2, 1]);
        }

        private void AddForEachDatabase(string sort, int[] expected)
        {
            foreach (var provider in Enum.GetValues<DatabaseProvider>())
            {
                Add(provider, sort, expected);
            }
        }
    }
}
