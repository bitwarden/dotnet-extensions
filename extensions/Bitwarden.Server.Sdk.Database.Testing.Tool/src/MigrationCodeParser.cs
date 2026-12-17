using Markdig.Parsers;
using Markdig.Syntax;

namespace Bitwarden.Server.Sdk.Database.Testing.Tool;

internal static class MigrationCodeParser
{
    /// <summary>
    /// Parses head and base C# snippets from a GitHub PR comment body.
    /// <list type="bullet">
    ///   <item>One <c>csharp</c> code block → same snippet runs on both head and base.</item>
    ///   <item>Two <c>csharp</c> code blocks → first is head, second is base.</item>
    /// </list>
    /// </summary>
    public static (string HeadCode, string BaseCode) Parse(string rawComment)
    {
        var document = MarkdownParser.Parse(rawComment);
        var codeBlocks = document.OfType<FencedCodeBlock>().Where(cb => cb.Info == "csharp").ToArray();

        return codeBlocks.Length switch
        {
            1 => (codeBlocks[0].Lines.ToString(), codeBlocks[0].Lines.ToString()),
            2 => (codeBlocks[0].Lines.ToString(), codeBlocks[1].Lines.ToString()),
            _ => throw new InvalidOperationException("Comment must contain 1 or 2 csharp code blocks."),
        };
    }
}
