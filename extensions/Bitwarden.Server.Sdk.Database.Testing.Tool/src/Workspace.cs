namespace Bitwarden.Server.Sdk.Database.Testing.Tool;

internal static class Workspace
{
    public static string Base(string tempDir) => Path.Combine(tempDir, "base");
    public static string Head(string tempDir) => Path.Combine(tempDir, "head");
    public static string BaseSnippet(string tempDir) => Path.Combine(Base(tempDir), "_migration_tester.cs");
    public static string HeadSnippet(string tempDir) => Path.Combine(Head(tempDir), "_migration_tester.cs");

    /// <summary>
    /// Written by <c>setup</c>, holding the repository the worktrees belong to. <c>cleanup</c> only
    /// removes a directory that has one.
    /// </summary>
    public static string Marker(string tempDir) => Path.Combine(tempDir, ".migration-tester");
}
