using System.Diagnostics;
using Bitwarden.Server.Sdk.Database.Testing.Tool.Commands;

namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Tests;

public class SetupCommandTests
{
    [Fact]
    public void PackageDirective_PinsTheToolsOwnLibraryVersion()
    {
        var repoRoot = Directory.CreateTempSubdirectory("migration-tester-tests-").FullName;
        try
        {
            var directive = SetupCommand.PackageDirective(repoRoot);

            Assert.Matches(@"^#:package Bitwarden\.Server\.Sdk\.Database\.Testing@\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", directive);
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public void PackageDirective_CentralPackageManagement_LeavesTheVersionToTheRepository()
    {
        var repoRoot = Directory.CreateTempSubdirectory("migration-tester-tests-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(repoRoot, "Directory.Packages.props"), "<Project />");

            Assert.Equal("#:package Bitwarden.Server.Sdk.Database.Testing", SetupCommand.PackageDirective(repoRoot));
        }
        finally
        {
            Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_ChecksOutBothSidesWithoutTouchingTheRepository()
    {
        var repo = Repository(commits: 2);
        string? tempDir = null;
        try
        {
            tempDir = await SetupCommand.RunAsync("HEAD", "HEAD~1", repo);

            Assert.True(File.Exists(Path.Combine(tempDir, "base", "_migration_tester.cs")));
            Assert.True(File.Exists(Path.Combine(tempDir, "head", "_migration_tester.cs")));
            Assert.Equal(Git(repo, "rev-parse", "HEAD~1"), Git(Path.Combine(tempDir, "base"), "rev-parse", "HEAD"));
            Assert.Equal(Git(repo, "rev-parse", "HEAD"), Git(Path.Combine(tempDir, "head"), "rev-parse", "HEAD"));

            // Nothing written into the repository's own working tree.
            Assert.Equal("", Git(repo, "status", "--porcelain"));
            Assert.Equal(3, Worktrees(repo));
        }
        finally
        {
            if (tempDir is not null)
            {
                await CleanupCommand.ExecuteAsync(tempDir);
            }

            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_DefaultRefs_TestTheCurrentCommitAgainstTheDefaultBranch()
    {
        // A clone has origin/HEAD, as a developer's checkout does.
        var upstream = Repository(commits: 1);
        var clone = Directory.CreateTempSubdirectory("migration-tester-tests-repo-").FullName;
        string? tempDir = null;
        try
        {
            Git(clone, "clone", "-q", upstream, ".");
            Git(clone, "checkout", "-q", "-b", "feature");
            Git(clone, "-c", "user.email=test@example.com", "-c", "user.name=test", "-c", "commit.gpgsign=false", "commit", "-q", "--allow-empty", "-m", "feature");

            tempDir = await SetupCommand.RunAsync("HEAD", "origin/HEAD", clone);

            Assert.Equal(Git(clone, "rev-parse", "origin/HEAD"), Git(Path.Combine(tempDir, "base"), "rev-parse", "HEAD"));
            Assert.Equal(Git(clone, "rev-parse", "feature"), Git(Path.Combine(tempDir, "head"), "rev-parse", "HEAD"));
        }
        finally
        {
            if (tempDir is not null)
            {
                await CleanupCommand.ExecuteAsync(tempDir);
            }

            Directory.Delete(clone, recursive: true);
            Directory.Delete(upstream, recursive: true);
        }
    }

    [Fact]
    public async Task Cleanup_RemovesTheWorkingDirectoryAndItsWorktrees()
    {
        var repo = Repository(commits: 1);
        try
        {
            var tempDir = await SetupCommand.RunAsync("HEAD", "HEAD", repo);

            Assert.Equal(0, await CleanupCommand.ExecuteAsync(tempDir));

            Assert.False(Directory.Exists(tempDir));
            Assert.Equal(1, Worktrees(repo));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact]
    public async Task Cleanup_DirectoryNotMadeBySetup_IsLeftAlone()
    {
        var dir = Directory.CreateTempSubdirectory("migration-tester-tests-other-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "keep.txt"), "mine");

            Assert.Equal(1, await CleanupCommand.ExecuteAsync(dir));

            Assert.Equal("mine", File.ReadAllText(Path.Combine(dir, "keep.txt")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_GitFails_RemovesItsWorkingDirectoryButNotTheRepository()
    {
        // No commits, so no ref resolves and the first worktree fails.
        var repo = Repository(commits: 0);
        try
        {
            var file = Path.Combine(repo, "keep.txt");
            File.WriteAllText(file, "mine");
            var before = WorkingDirectories();

            await Assert.ThrowsAsync<InvalidOperationException>(() => SetupCommand.RunAsync("HEAD", "HEAD", repo));

            Assert.Equal(before, WorkingDirectories());
            Assert.Equal("mine", File.ReadAllText(file));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_HeadFailsAfterBaseWasCheckedOut_RemovesTheBaseWorktree()
    {
        var repo = Repository(commits: 1);
        try
        {
            var before = WorkingDirectories();

            await Assert.ThrowsAsync<InvalidOperationException>(() => SetupCommand.RunAsync("no-such-ref", "HEAD", repo));

            Assert.Equal(before, WorkingDirectories());
            Assert.Equal(1, Worktrees(repo));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    private static string Repository(int commits)
    {
        var repo = Directory.CreateTempSubdirectory("migration-tester-tests-repo-").FullName;
        Git(repo, "init", "-q");
        for (var i = 0; i < commits; i++)
        {
            Git(repo, "-c", "user.email=test@example.com", "-c", "user.name=test", "-c", "commit.gpgsign=false", "commit", "-q", "--allow-empty", "-m", $"commit {i}");
        }

        return repo;
    }

    private static int Worktrees(string repo)
        => Git(repo, "worktree", "list", "--porcelain").Split('\n').Count(line => line.StartsWith("worktree ", StringComparison.Ordinal));

    private static string[] WorkingDirectories()
        => Directory.GetDirectories(Path.GetTempPath(), "migration-tester-*")
            .Where(d => !Path.GetFileName(d).StartsWith("migration-tester-tests-", StringComparison.Ordinal))
            .Order()
            .ToArray();

    private static string Git(string workingDir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(" ", args)}: {stderr.Result}");
        return output;
    }
}
