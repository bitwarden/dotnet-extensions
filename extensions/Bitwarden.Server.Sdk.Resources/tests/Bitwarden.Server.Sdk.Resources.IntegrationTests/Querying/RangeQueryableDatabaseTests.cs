using Bitwarden.Server.Sdk.Database;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.EntityFrameworkCore;

namespace Bitwarden.Server.Sdk.Resources.IntegrationTests.Querying;

public sealed class RangeQueryableDatabaseTests(GadgetDatabases databases)
{
    [Theory]
    [ClassData(typeof(EachDatabase))]
    public async Task Within_NumbersWithAnExclusiveUpperBound_ReturnsTheRowsInside(DatabaseProvider provider)
    {
        await using var context = await databases.ContextAsync(provider);

        var actual = await context.Gadgets
            .Within(row => row.Count, new Range<int>(1, true, 3, false))
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(TestContext.Current.CancellationToken);

        Assert.Equal([1, 2], actual);
    }

    [Theory]
    [ClassData(typeof(EachDatabase))]
    public async Task Within_InstantsWithAnExclusiveLowerBound_ReturnsTheRowsInside(DatabaseProvider provider)
    {
        await using var context = await databases.ContextAsync(provider);

        var actual = await context.Gadgets
            .Within(row => row.Seen, new Range<DateTimeOffset>(GadgetRow.All[0].Seen, false, GadgetRow.All[2].Seen, true))
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(TestContext.Current.CancellationToken);

        Assert.Equal([2, 3], actual);
    }
}
