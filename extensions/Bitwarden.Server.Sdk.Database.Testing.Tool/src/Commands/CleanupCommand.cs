namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Commands;

internal static class CleanupCommand
{
    /// <summary>
    /// Removes a working directory made by <c>setup</c>, and its worktrees from the repository. Refuses
    /// any directory <c>setup</c> didn't make, so pointing it at the wrong one deletes nothing.
    /// </summary>
    public static async Task<int> ExecuteAsync(string tempDir)
    {
        tempDir = Path.GetFullPath(tempDir);
        var marker = Workspace.Marker(tempDir);

        if (!File.Exists(marker))
        {
            Console.Error.WriteLine($"{tempDir} wasn't made by 'migration-tester setup', so it's left alone.");
            return 1;
        }

        var repoRoot = File.ReadAllText(marker).Trim();
        var worktrees = new[] { Workspace.Base(tempDir), Workspace.Head(tempDir) }.Where(Directory.Exists);

        return await SetupCommand.RemoveAsync(tempDir, repoRoot, worktrees) ? 0 : 1;
    }
}
