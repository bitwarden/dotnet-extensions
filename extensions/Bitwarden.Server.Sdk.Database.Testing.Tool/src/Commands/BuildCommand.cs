namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Commands;

internal static class BuildCommand
{
    public static async Task<int> ExecuteAsync(string tempDir)
    {
        var headFile = Workspace.HeadSnippet(tempDir);
        var baseFile = Workspace.BaseSnippet(tempDir);

        if (!File.Exists(headFile) || !File.Exists(baseFile))
        {
            Console.Error.WriteLine("Snippets not found. Run 'migration-tester setup' or 'migration-tester parse' first.");
            return 1;
        }

        var baseBuild = await SnippetRunner.BuildAsync(baseFile, "base");
        if (!baseBuild.Success)
        {
            Console.Write(CommentBuilder.BuildFailure("base", baseBuild.Output));
            return 1;
        }

        var headBuild = await SnippetRunner.BuildAsync(headFile, "head");
        if (!headBuild.Success)
        {
            Console.Write(CommentBuilder.BuildFailure("head", headBuild.Output));
            return 1;
        }

        return 0;
    }
}
