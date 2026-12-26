using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class InvalidCursorExceptionTests
{
    [Fact]
    public void Errors_AreOne422AtTheParameter_SayingWhyAndWhatToDo()
    {
        var actual = Assert.Single(new InvalidCursorException("abc", "it was not issued by this operation.").Errors);

        Assert.Equal("422", actual.Status);
        Assert.Equal(ErrorCodes.InvalidValue, actual.Code);
        Assert.Equal(ErrorTitles.InvalidValue, actual.Title);
        Assert.Equal("page[after]", actual.Source!.Parameter);
        Assert.Equal(
            "'page[after]' is not a cursor this operation can continue from: it was not issued by this operation. "
            + "Start again without it. ('abc')",
            actual.Detail);
    }

    [Fact]
    public void Errors_ALongCursor_IsQuotedOnlyToItsFirstFortyCharacters()
    {
        var cursor = new string('a', 40) + "TAIL";

        var actual = Assert.Single(new InvalidCursorException(cursor, "reason.").Errors).Detail!;

        Assert.Contains($"('{new string('a', 40)}…')", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("TAIL", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void Errors_ACursorOfFortyCharacters_IsQuotedWhole()
    {
        var cursor = new string('b', 40);

        Assert.Contains($"('{cursor}')", Assert.Single(new InvalidCursorException(cursor, "reason.").Errors).Detail!, StringComparison.Ordinal);
    }

    [Fact]
    public void Message_DoesNotQuoteTheCursor()
    {
        var actual = new InvalidCursorException("secretish", "reason.");

        Assert.Equal("'page[after]' cannot be used: reason.", actual.Message);
    }
}
