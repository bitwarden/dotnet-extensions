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
        sb.AppendLine("```");
        sb.AppendLine(buildOutput.Trim());
        sb.AppendLine("```");
        return sb.ToString();
    }

    public static string RuntimeFailure(string side, string stderr)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### {Capitalise(side)} snippet failed");
        sb.AppendLine();
        sb.AppendLine("```");
        sb.AppendLine(stderr.Trim());
        sb.AppendLine("```");
        return sb.ToString();
    }

    public static string Success(string baseOutput, string data, string headOutput)
    {
        var sb = new StringBuilder();

        AppendOutput(sb, "Base output", baseOutput);

        sb.AppendLine("### Data passed to head");
        sb.AppendLine();
        sb.AppendLine("```json");
        sb.AppendLine(data.Trim());
        sb.AppendLine("```");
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
        sb.AppendLine("```");
        sb.AppendLine(output.Trim());
        sb.AppendLine("```");
        sb.AppendLine();
    }

    private static string Capitalise(string s) =>
        s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
