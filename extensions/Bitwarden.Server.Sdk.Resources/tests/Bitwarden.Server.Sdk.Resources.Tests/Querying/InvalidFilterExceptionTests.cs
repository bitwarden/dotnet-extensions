using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// A filter value refused: a 422 at the filter's parameter, either saying what was expected and
/// what came instead, or in the words of whoever refused it.
/// </summary>
public sealed class InvalidFilterExceptionTests
{
    [Fact]
    public void Errors_FromAnExpectation_SayWhatWasExpectedAndWhatCame()
    {
        var refused = new InvalidFilterException("filter[id]", "x", "expects a number");

        var actual = Assert.Single(refused.Errors);

        Assert.Equal("422", actual.Status);
        Assert.Equal(ErrorCodes.InvalidValue, actual.Code);
        Assert.Equal(ErrorTitles.InvalidValue, actual.Title);
        Assert.Equal("filter[id]", actual.Source!.Parameter);
        Assert.Equal("'filter[id]' expects a number, not 'x'.", actual.Detail);
    }

    [Fact]
    public void Because_TakesTheDetailAsWritten()
    {
        var refused = InvalidFilterException.Because("filter[at]", "No range ends before it starts.");

        var actual = Assert.Single(refused.Errors);

        Assert.Equal("No range ends before it starts.", actual.Detail);
        Assert.Equal("filter[at]", actual.Source!.Parameter);
    }

    [Fact]
    public void Message_FromAnExpectation_LeavesOutTheValue()
    {
        var refused = new InvalidFilterException("filter[id]", "user@example.com", "expects a number");

        Assert.Equal("'filter[id]' expects a number.", refused.Message);
    }

    [Fact]
    public void Message_FromBecause_LeavesOutTheDetail()
    {
        var refused = InvalidFilterException.Because("filter[id]", "'user@example.com' names nothing.");

        Assert.Equal("'filter[id]' cannot be used as it was sent.", refused.Message);
    }
}
