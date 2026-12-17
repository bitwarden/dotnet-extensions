namespace Bitwarden.Server.Sdk.Resources.Caching.Tests;

/// <summary>
/// Cacheable reads a client couldn't repeat, with the refusal each gets as the host starts.
/// </summary>
public sealed class UnrepeatableReadRefusals : TheoryData<string, string>
{
    public UnrepeatableReadRefusals()
    {
        Add(new TheoryDataRow<string, string>(
            "filtered",
            """
            The service's endpoints do not meet the standards:
              - BooksEndpoints.GetBookFiltered reads Book through its cacheable query, but it has endpoint filters, which run before the read and a client can't repeat. A client can repeat only a scope and the row's owner, so a cached copy would answer callers the service refuses.
            """)
        { TestDisplayName = "An endpoint with filters" });
        Add(new TheoryDataRow<string, string>(
            "with-more",
            """
            The service's endpoints do not meet the standards:
              - BooksEndpoints.GetBookTakingMore reads Book through its cacheable query, but it takes 'database' besides the id, the fieldset, a cancellation token and the query. A client can repeat only a scope and the row's owner, so a cached copy would answer callers the service refuses.
            """)
        { TestDisplayName = "An endpoint taking more than the read" });
        Add(new TheoryDataRow<string, string>(
            "by-policy",
            """
            The service's endpoints do not meet the standards:
              - BooksEndpoints.GetBookByPolicy reads Book through its cacheable query, but it demands a requirement or policy of its own. A client can repeat only a scope and the row's owner, so a cached copy would answer callers the service refuses.
            """)
        { TestDisplayName = "An endpoint demanding a policy" });
        Add(new TheoryDataRow<string, string>(
            "any-scope",
            """
            The service's endpoints do not meet the standards:
              - 'BooksEndpoints.GetBookAnyScope' is marked [AnyScope], which checks scopes only. Declare its organization and user optional, its provider optional or forbidden, and check the rest in the operation.
              - BooksEndpoints.GetBookAnyScope reads Book through its cacheable query, but it accepts any of several scopes. A client can repeat only a scope and the row's owner, so a cached copy would answer callers the service refuses.
            """)
        { TestDisplayName = "An endpoint accepting any of several scopes" });
        Add(new TheoryDataRow<string, string>(
            "anonymous",
            """
            The service's endpoints do not meet the standards:
              - BooksEndpoints.GetBookAnonymously reads Book through its cacheable query, but it is anonymous. A client can repeat only a scope and the row's owner, so a cached copy would answer callers the service refuses.
            """)
        { TestDisplayName = "An anonymous endpoint" });
        Add(new TheoryDataRow<string, string>(
            "self-authorized",
            """
            The service's endpoints do not meet the standards:
              - BooksEndpoints.GetBookSelfAuthorized reads Book through its cacheable query, but it authorizes the caller itself (IAuthorizesOperation). A client can repeat only a scope and the row's owner, so a cached copy would answer callers the service refuses.
            """)
        { TestDisplayName = "An endpoint authorizing the caller itself" });
    }
}
