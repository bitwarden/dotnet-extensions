using System.Text;

namespace Bitwarden.Server.Sdk.Database.Testing.Tool;

/// <summary>
/// Builds a GitHub-compatible Markdown comment from the results of a migration test run.
/// The comment is written to stdout so it can be captured and uploaded by the calling workflow.
/// </summary>
internal static class CommentBuilder
{
    public static string BuildFailure(string side, string buildOutput)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### {Capitalise(side)} snippet failed to compile");
        sb.AppendLine();
        AppendBlock(sb, buildOutput);
        return sb.ToString();
    }

    public static string RuntimeFailure(string side, string stderr)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### {Capitalise(side)} snippet failed");
        sb.AppendLine();
        AppendBlock(sb, stderr);
        return sb.ToString();
    }

    public static string Success(string baseOutput, string data, string headOutput)
    {
        var sb = new StringBuilder();

        AppendOutput(sb, "Base output", baseOutput);

        sb.AppendLine("### Data passed to head");
        sb.AppendLine();
        AppendBlock(sb, data, "json");
        sb.AppendLine();

        AppendOutput(sb, "Head output", headOutput);

        return sb.ToString().TrimEnd() + System.Environment.NewLine;
    }

    private static void AppendOutput(StringBuilder sb, string title, string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return;
        }

        sb.AppendLine($"### {title}");
        sb.AppendLine();
        AppendBlock(sb, output);
        sb.AppendLine();
    }

    /// <summary>
    /// Fences <paramref name="content"/> with one backtick more than its longest run of backticks, so
    /// nothing in it can close the block early and render the rest of the comment as Markdown.
    /// </summary>
    private static void AppendBlock(StringBuilder sb, string content, string language = "")
    {
        content = content.Trim();
        var fence = new string('`', Math.Max(3, LongestBacktickRun(content) + 1));

        sb.AppendLine(fence + language);
        sb.AppendLine(content);
        sb.AppendLine(fence);
    }

    private static int LongestBacktickRun(string content)
    {
        int longest = 0, current = 0;
        foreach (var c in content)
        {
            current = c == '`' ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }

        return longest;
    }

    private static string Capitalise(string s) =>
        s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
