namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Tests;

public class MigrationCodeParserTests
{
    [Fact]
    public void Parse_TwoBlocks_FirstIsHeadSecondIsBase()
    {
        var (headCode, baseCode) = MigrationCodeParser.Parse(
            """
            /test-edd

            This is my test here:
            ```csharp
            context.Services.GetRequiredService<ISendRepository>();
            ```

            This is some **other** stuff:

            ```csharp
            context.Services.GetRequiredService<ICipherRepository>();
            ```
            """);

        Assert.Equal("context.Services.GetRequiredService<ISendRepository>();", headCode);
        Assert.Equal("context.Services.GetRequiredService<ICipherRepository>();", baseCode);
    }

    [Fact]
    public void Parse_OneBlock_RunsOnBothSides()
    {
        var (headCode, baseCode) = MigrationCodeParser.Parse(
            """
            ```csharp
            var x = 1;
            ```
            """);

        Assert.Equal("var x = 1;", headCode);
        Assert.Equal("var x = 1;", baseCode);
    }

    [Fact]
    public void Parse_IgnoresBlocksInOtherLanguages()
    {
        var (headCode, _) = MigrationCodeParser.Parse(
            """
            ```json
            {}
            ```

            ```csharp
            var x = 1;
            ```
            """);

        Assert.Equal("var x = 1;", headCode);
    }

    [Theory]
    [ClassData(typeof(WrongNumberOfBlocks))]
    public void Parse_WrongNumberOfBlocks_Throws(string comment)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => MigrationCodeParser.Parse(comment));

        Assert.Equal("Comment must contain 1 or 2 csharp code blocks.", exception.Message);
    }

    public sealed class WrongNumberOfBlocks : TheoryData<string>
    {
        public WrongNumberOfBlocks()
        {
            Add(new TheoryDataRow<string>("No code here.") { TestDisplayName = "No code blocks" });
            Add(new TheoryDataRow<string>(
                """
                ```csharp
                a
                ```

                ```csharp
                b
                ```

                ```csharp
                c
                ```
                """)
            { TestDisplayName = "Three code blocks" });
        }
    }
}
