namespace Bitwarden.Server.Sdk.Resources.Caching.Tests;

/// <summary>
/// Shapes of a cached read-many's endpoint that a client couldn't repeat, with the refusal each gets as the host starts.
/// </summary>
public sealed class ReadManyShapeRefusals : TheoryData<string, string>
{
    public ReadManyShapeRefusals()
    {
        Add(new TheoryDataRow<string, string>(
            "filtered",
            """
            The service's endpoints do not meet the standards:
              - OpenLoansEndpoints.ListOpenLoansFiltered serves the cached read-many OpenLoansList, but it takes 'title' besides the fieldset, the page number, the page size, a cancellation token and the read, so it could answer by something a client can't repeat (a filter, a sort). A client repeats only the read's scope, its party and the page, so a cached copy would answer callers the service refuses or a page the service wouldn't give.
            """)
        { TestDisplayName = "An endpoint taking a filter" });
        Add(new TheoryDataRow<string, string>(
            "sorted",
            """
            The service's endpoints do not meet the standards:
              - OpenLoansEndpoints.ListOpenLoansSorted serves the cached read-many OpenLoansList, but it takes 'sort' besides the fieldset, the page number, the page size, a cancellation token and the read, so it could answer by something a client can't repeat (a filter, a sort). A client repeats only the read's scope, its party and the page, so a cached copy would answer callers the service refuses or a page the service wouldn't give.
            """)
        { TestDisplayName = "An endpoint taking a sort" });
        Add(new TheoryDataRow<string, string>(
            "unpaged",
            """
            The service's endpoints do not meet the standards:
              - OpenLoansEndpoints.ListOpenLoansUnpaged serves the cached read-many OpenLoansList, but it doesn't take the page number and the page size. A client repeats only the read's scope, its party and the page, so a cached copy would answer callers the service refuses or a page the service wouldn't give.
            """)
        { TestDisplayName = "An unpaged endpoint" });
        Add(new TheoryDataRow<string, string>(
            "small-pages",
            """
            The service's endpoints do not meet the standards:
              - OpenLoansEndpoints.ListOpenLoansInSmallPages serves the cached read-many OpenLoansList, but its page holds at most 10, fewer than the 200 an entry holds. A client repeats only the read's scope, its party and the page, so a cached copy would answer callers the service refuses or a page the service wouldn't give.
            """)
        { TestDisplayName = "Pages smaller than an entry" });
        Add(new TheoryDataRow<string, string>(
            "organization-optional",
            """
            The service's endpoints do not meet the standards:
              - OpenLoansEndpoints.ListOpenLoansInAnOrganization serves the cached read-many OpenLoansList, but it doesn't forbid the organization in context. A client repeats only the read's scope, its party and the page, so a cached copy would answer callers the service refuses or a page the service wouldn't give.
            """)
        { TestDisplayName = "An endpoint allowing an organization" });
        Add(new TheoryDataRow<string, string>(
            "any-scope",
            """
            The service's endpoints do not meet the standards:
              - 'OpenLoansEndpoints.ListOpenLoansAnyScope' is marked [AnyScope], which checks scopes only. Declare its organization and user optional, its provider optional or forbidden, and check the rest in the operation.
              - OpenLoansEndpoints.ListOpenLoansAnyScope serves the cached read-many OpenLoansList, but it accepts any of several scopes. A client repeats only the read's scope, its party and the page, so a cached copy would answer callers the service refuses or a page the service wouldn't give.
            """)
        { TestDisplayName = "An endpoint accepting any of several scopes" });
        Add(new TheoryDataRow<string, string>(
            "filter",
            """
            The service's endpoints do not meet the standards:
              - OpenLoansEndpoints.ListOpenLoans serves the cached read-many OpenLoansList, but it has endpoint filters, which run before the read and a client can't repeat. A client repeats only the read's scope, its party and the page, so a cached copy would answer callers the service refuses or a page the service wouldn't give.
            """)
        { TestDisplayName = "An endpoint with filters" });
    }
}
