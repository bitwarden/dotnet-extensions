using System.Diagnostics;

namespace Bitwarden.Server.Sdk.Database.Testing.Tool;

internal static class SnippetRunner
{
    /// <summary>
    /// Compiles the snippet with <c>dotnet build</c>, passing <paramref name="side"/> as the
    /// <c>BitMigrationTestSide</c> property so the package's build targets inject the matching <c>Create()</c> helper.
    /// </summary>
    public static async Task<SnippetBuildResult> BuildAsync(string snippetFile, string side)
    {
        var psi = Build("build", snippetFile);
        psi.ArgumentList.Add($"-p:BitMigrationTestSide={side}");

        using var process = Start(psi);
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        return new SnippetBuildResult(process.ExitCode == 0, await stdoutTask + await stderrTask);
    }

    /// <summary>
    /// Runs the already-compiled snippet with <c>dotnet run --no-build</c> against <paramref name="database"/>,
    /// passing data between the snippets through <paramref name="dataFile"/> and naming
    /// <paramref name="workingDir"/>, which holds their <c>config.json</c>.
    /// </summary>
    public static async Task<SnippetRunResult> RunAsync(string snippetFile, TestDatabase database, string dataFile, string workingDir)
    {
        var psi = Build("run", snippetFile);
        psi.ArgumentList.Add("--no-build");
        // Empty, so a snippet that reads stdin doesn't wait on ours.
        psi.RedirectStandardInput = true;
        MigrationTestDatabase.AddTo(psi.Environment, database);
        psi.Environment[MigrationServices.DataVariable] = dataFile;
        psi.Environment[MigrationServices.WorkingDirectoryVariable] = workingDir;

        using var process = Start(psi);
        process.StandardInput.Close();

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        return new SnippetRunResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static ProcessStartInfo Build(string verb, string snippetFile) => new()
    {
        FileName = "dotnet",
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        WorkingDirectory = Path.GetDirectoryName(snippetFile),
        ArgumentList = { verb, snippetFile },
    };

    private static Process Start(ProcessStartInfo psi) =>
        Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet process.");
}
