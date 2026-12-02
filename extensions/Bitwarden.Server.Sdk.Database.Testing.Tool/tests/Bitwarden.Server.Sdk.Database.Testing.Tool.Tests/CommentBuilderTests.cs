namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Tests;

public class CommentBuilderTests
{
    [Fact]
    public void BuildFailure_NamesTheSideAndFencesTheOutput()
    {
        var comment = CommentBuilder.BuildFailure("base", "  error CS1002\n");

        Assert.Equal("### Base snippet failed to compile\n\n```\nerror CS1002\n```\n", comment.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Success_ShowsBothSnippetsOutputAndTheData()
    {
        var comment = CommentBuilder.Success("Created order 1\n", """{"orderId":1}""", "Total: 42\n");

        Assert.Equal(
            """
            ### Base output

            ```
            Created order 1
            ```

            ### Data passed to head

            ```json
            {"orderId":1}
            ```

            ### Head output

            ```
            Total: 42
            ```

            """,
            comment.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Success_OmitsEmptyOutput()
    {
        var comment = CommentBuilder.Success("", "{}", "  ");

        Assert.Equal("### Data passed to head\n\n```json\n{}\n```\n", comment.ReplaceLineEndings("\n"));
    }
}
