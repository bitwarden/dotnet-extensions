namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Commands;

internal static class ParseCommand
{
    public static void Run(string? comment, string tempDir)
    {
        comment ??= Console.In.ReadToEnd();

        var (headCode, baseCode) = MigrationCodeParser.Parse(comment);

        File.WriteAllText(Workspace.HeadSnippet(tempDir), headCode);
        File.WriteAllText(Workspace.BaseSnippet(tempDir), baseCode);
    }
}
