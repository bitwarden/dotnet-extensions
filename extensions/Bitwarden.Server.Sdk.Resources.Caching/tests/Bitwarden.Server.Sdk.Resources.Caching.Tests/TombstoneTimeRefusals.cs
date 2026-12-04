namespace Bitwarden.Server.Sdk.Resources.Caching.Tests;

/// <summary>
/// Times a tombstone would not outlive, as a commit allowance and whether the read declares a brief lifetime, with the
/// refusal each gets as the host starts.
/// </summary>
public sealed class TombstoneTimeRefusals : TheoryData<string?, bool, string>
{
    public TombstoneTimeRefusals()
    {
        Add(new TheoryDataRow<string?, bool, string>(
            "00:00:10",
            false,
            "Caching:Owned:CommitAllowance (00:00:10) must exceed the database's command timeout (00:00:30) plus "
            + "Caching:Owned:FillLimit (00:00:05): an arrival's tombstone living less could be gone before a fill read "
            + "before its change committed arrives.")
        { TestDisplayName = "A commit allowance within the command timeout and the fill limit" });
        Add(new TheoryDataRow<string?, bool, string>(
            null,
            true,
            "The service cache's tombstones live 00:00:01, the longest declared lifetime, which must exceed "
            + "Caching:Owned:FillLimit (00:00:05) plus Caching:Owned:CommitAllowance (00:01:00): a tombstone gone sooner "
            + "lets a fill read before its change put the old row back.")
        { TestDisplayName = "Tombstones living less than the fill limit and the commit allowance" });
    }
}
