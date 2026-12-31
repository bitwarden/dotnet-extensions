namespace Bitwarden.Server.Sdk.Database.Testing.Tool;

/// <summary>
/// Whether a snippet compiled, and what <c>dotnet build</c> printed.
/// </summary>
internal sealed record SnippetBuildResult(bool Success, string Output);
