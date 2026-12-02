namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Commands;

internal static class RunCommand
{
    /// <summary>
    /// Builds both snippets, then runs base and head against one database. Each snippet's
    /// <c>Create</c> migrates the database with that snippet's code, so base migrates with the code
    /// before the change and head with the code after it.
    /// </summary>
    public static async Task<int> ExecuteAsync(string tempDir, DatabaseProvider? provider)
    {
        tempDir = Path.GetFullPath(tempDir);
        var headFile = Workspace.HeadSnippet(tempDir);
        var baseFile = Workspace.BaseSnippet(tempDir);

        TestDatabaseTarget target;
        try
        {
            target = MigrationTestDatabase.Select(MigrationTestDatabase.LoadConfiguration(tempDir), provider);
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        // Before starting a database, and so snippets edited since the last build don't run stale.
        if (await BuildCommand.ExecuteAsync(tempDir) != 0)
        {
            return 1;
        }

        Console.Error.WriteLine($"Using {target.Provider}...");
        var database = await target.GetDatabaseAsync();

        // A fresh file each run, so head can't read what an earlier run's base wrote.
        var dataFile = Path.Combine(tempDir, "migration-test-data.json");
        File.Delete(dataFile);

        Console.Error.WriteLine("Running base...");
        var baseRun = await SnippetRunner.RunAsync(baseFile, database, dataFile, tempDir);
        if (baseRun.ExitCode != 0)
        {
            Console.Write(CommentBuilder.RuntimeFailure("base", baseRun.Stderr));
            return 1;
        }

        if (!File.Exists(dataFile))
        {
            Console.Write(CommentBuilder.RuntimeFailure(
                "base",
                "The base snippet exited without writing its output. It's written when the snippet exits normally, after calling Create."));
            return 1;
        }

        Console.Error.WriteLine("Running head...");
        var headRun = await SnippetRunner.RunAsync(headFile, database, dataFile, tempDir);
        if (headRun.ExitCode != 0)
        {
            Console.Write(CommentBuilder.RuntimeFailure("head", headRun.Stderr));
            return 1;
        }

        Console.Write(CommentBuilder.Success(baseRun.Stdout, File.ReadAllText(dataFile), headRun.Stdout));
        return 0;
    }
}
