namespace Bitwarden.Server.Sdk.Resources.Caching.Tests;

/// <summary>
/// Cached reads shaped beyond their includes, with the refusal each gets as the host starts.
/// </summary>
public sealed class ShapedReadRefusals : TheoryData<Type, string>
{
    public ShapedReadRefusals()
    {
        Add(new TheoryDataRow<Type, string>(
            typeof(FilteredShelfQuery),
            "Shelf's cached read includes Placements, which the service cache can't invalidate: a filtered include: the rows it "
            + "leaves out are a rule a client can't repeat. Leave it out of the cached read, or cache what it adds elsewhere.")
        { TestDisplayName = "A filtered include" });
        Add(new TheoryDataRow<Type, string>(
            typeof(NarrowedShelfQuery),
            "Shelf's cached read shapes its query with Where, which a client of the cache can't repeat. "
            + "A cached read may only include navigations (Include).")
        { TestDisplayName = "A read narrowed with Where" });
        Add(new TheoryDataRow<Type, string>(
            typeof(DeepShelfQuery),
            "Shelf's cached read includes [Microsoft.EntityFrameworkCore.Query.EntityQueryRootExpression].Include(\"Placements.Shelf\"), "
            + "which the service cache can't invalidate: not a navigation of the cached row itself. "
            + "Leave it out of the cached read, or cache what it adds elsewhere.")
        { TestDisplayName = "An include of an include" });
    }
}
