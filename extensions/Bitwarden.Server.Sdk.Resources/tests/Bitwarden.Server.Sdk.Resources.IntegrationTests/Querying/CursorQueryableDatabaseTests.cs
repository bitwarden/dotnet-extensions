using Bitwarden.Server.Sdk.Database;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Resources.IntegrationTests.Querying;

public sealed class CursorQueryableDatabaseTests(GadgetDatabases databases)
{
    [Theory]
    [ClassData(typeof(EachSort))]
    public async Task Page_WalkedOneRowAtATime_ReturnsEveryRowOnceInOrder(DatabaseProvider provider, string sort, int[] expected)
    {
        var bound = SortBinding.Bind(new QueryCollection(new Dictionary<string, StringValues> { ["sort"] = sort }), typeof(Gadget))!;
        await using var context = await databases.ContextAsync(provider);
        var seen = new List<int>();
        string? after = null;

        do
        {
            var page = new CursorPage { Size = 1, After = after };
            var rows = await context.Gadgets
                .Page(page, bound, row => row.Id)
                .ToListAsync(TestContext.Current.CancellationToken);
            var paged = rows.ToCursorPage(page, bound, row => row.Id, row => row.Id);

            seen.AddRange(paged.Items);
            after = paged.Cursor;
        }
        while (after is not null && seen.Count <= expected.Length);

        Assert.Equal(expected, seen);
    }

    public sealed class EachSort : TheoryData<DatabaseProvider, string, int[]>
    {
        public EachSort()
        {
            AddForEachDatabase("name", [1, 3, 2]);
            AddForEachDatabase("-name", [2, 3, 1]);
            AddForEachDatabase("-count", [3, 2, 1]);
            AddForEachDatabase("active", [2, 1, 3]);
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
