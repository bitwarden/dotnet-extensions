using System.Diagnostics;
using System.Reflection;

namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Commands;

internal static class SetupCommand
{
    // The library version this tool ships with, so the snippets it writes run the same version.
    private static readonly string s_packageVersion = typeof(TestDatabases).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion
        .Split('+')[0];

    private static string BaseStub(string packageDirective) => $$"""
        {{packageDirective}}

        // Create migrates every schema registered here with this checkout's code before returning.
        var context = Create(services =>
        {
            // TODO: register the schema, such as services.AddOrderDatabase()
        });

        // TODO: write data with the code from before the change, and record what head should find in context.Output
        // context.Output["example"] = "value";

        """;

    private static string HeadStub(string packageDirective) => $$"""
        {{packageDirective}}

        // Create migrates every schema registered here with this checkout's code before returning.
        var context = Create(services =>
        {
            // TODO: register the schema, such as services.AddOrderDatabase()
        });

        // TODO: check, with the code from after the change, that the data base wrote survived its migrations
        // var value = context.Input["example"]?.GetValue<string>();

        """;

    /// <summary>
    /// Creates a working directory holding <c>base/</c> and <c>head/</c>, each a detached worktree of the
    /// repository, with a snippet stub in each. Both are the tool's own, so nothing is written into the
    /// repository's working tree.
    /// </summary>
    /// <returns>The working directory.</returns>
    public static async Task<string> RunAsync(string headRef, string baseRef, string repoDir)
    {
        repoDir = Path.GetFullPath(repoDir);
        var repoRoot = await GetRepoRootAsync(repoDir);
        var tempDir = Directory.CreateTempSubdirectory("migration-tester-").FullName;
        var added = new List<string>();

        try
        {
            File.WriteAllText(Workspace.Marker(tempDir), repoRoot);

            foreach (var (dir, gitRef) in new[] { (Workspace.Base(tempDir), baseRef), (Workspace.Head(tempDir), headRef) })
            {
                await RunGitAsync(repoRoot, "worktree", "add", "--detach", dir, gitRef);
                added.Add(dir);
            }

            var packageDirective = PackageDirective(repoRoot);
            File.WriteAllText(Workspace.HeadSnippet(tempDir), HeadStub(packageDirective));
            File.WriteAllText(Workspace.BaseSnippet(tempDir), BaseStub(packageDirective));
        }
        catch
        {
            await RemoveAsync(tempDir, repoRoot, added);
            throw;
        }

        Console.Error.WriteLine($"base → {Workspace.Base(tempDir)} ({baseRef})");
        Console.Error.WriteLine($"head → {Workspace.Head(tempDir)} ({headRef})");

        return tempDir;
    }

    /// <summary>
    /// Removes <paramref name="worktrees"/> from the repository, then <paramref name="tempDir"/>. Best
    /// effort: a failure here is reported, never thrown, so it can't hide the error that led to it.
    /// </summary>
    internal static async Task<bool> RemoveAsync(string tempDir, string repoRoot, IEnumerable<string> worktrees)
    {
        var removed = true;

        foreach (var worktree in worktrees)
        {
            try
            {
                await RunGitAsync(repoRoot, "worktree", "remove", "--force", worktree);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Couldn't remove the worktree {worktree}: {ex.Message}");
                removed = false;
            }
        }

        try
        {
            Directory.Delete(tempDir, recursive: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Couldn't remove {tempDir}: {ex.Message}");
            removed = false;
        }

        return removed;
    }

    /// <summary>
    /// The snippets' reference to the testing package. Under central package management a reference
    /// can't carry a version, so it takes the one the repository pins.
    /// </summary>
    internal static string PackageDirective(string repoRoot)
        => File.Exists(Path.Combine(repoRoot, "Directory.Packages.props"))
            ? "#:package Bitwarden.Server.Sdk.Database.Testing"
            : $"#:package Bitwarden.Server.Sdk.Database.Testing@{s_packageVersion}";

    private static async Task<string> GetRepoRootAsync(string workingDir)
    {
        var psi = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDir,
            ArgumentList = { "rev-parse", "--show-toplevel" },
        };
        using var process = Process.Start(psi)!;
        var stderrTask = process.StandardError.ReadToEndAsync();
        var output = (await process.StandardOutput.ReadToEndAsync()).Trim();
        await process.WaitForExitAsync();
        await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Not a git repository: {workingDir}");
        }

        return output;
    }

    internal static async Task RunGitAsync(string workingDir, params string[] gitArgs)
    {
        var psi = new ProcessStartInfo("git")
        {
            // Our stdout is only the working directory, which callers capture with $(...).
            RedirectStandardOutput = true,
            UseShellExecute = false,
            WorkingDirectory = workingDir,
        };
        foreach (var arg in gitArgs)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        await Console.Error.WriteAsync(await process.StandardOutput.ReadToEndAsync());
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(" ", gitArgs)} failed with exit code {process.ExitCode}.");
        }
    }
}
