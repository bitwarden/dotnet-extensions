namespace Bitwarden.Server.Sdk.Database.Testing.Tool;

/// <summary>
/// How a snippet run ended, and what it wrote to stdout and stderr.
/// </summary>
internal sealed record SnippetRunResult(int ExitCode, string Stdout, string Stderr);
