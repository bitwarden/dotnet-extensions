namespace Bitwarden.Server.Sdk.IntegrationTests;

public class SdkListDeploymentFilesTests
{
    [Fact]
    public void ListDeploymentFiles_IncludesCsprojPath()
    {
        using var project = CreateProject();

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.Contains(project.ProjectPath, ListedFiles(result));
    }

    [Fact]
    public void ListDeploymentFiles_IncludesSourceFiles()
    {
        using var project = CreateProject()
            .WithFile("MyClass.cs", "public class MyClass {}");

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.Contains(Path.Combine(project.Directory, "MyClass.cs"), ListedFiles(result));
    }

    [Fact]
    public void ListDeploymentFiles_IncludesBitDeploymentInputItems()
    {
        using var project = CreateProject()
            .WithFile("appsettings.json", "{}")
            .WithItem("BitDeploymentInput", "appsettings.json");

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.Contains(Path.Combine(project.Directory, "appsettings.json"), ListedFiles(result));
    }

    [Fact]
    public void ListDeploymentFiles_NoDuplicatesWithDiamondDependencies()
    {
        using var d = CreateProject()
            .WithFile("D.cs", "public class D {}")
            .WriteWithoutBuilding();
        using var b = CreateProject()
            .WithItem("ProjectReference", d.ProjectPath)
            .WriteWithoutBuilding();
        using var c = CreateProject()
            .WithItem("ProjectReference", d.ProjectPath)
            .WriteWithoutBuilding();
        using var a = CreateProject()
            .WithItem("ProjectReference", b.ProjectPath)
            .WithItem("ProjectReference", c.ProjectPath);

        var result = ListDeploymentFiles(a);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        var listedFiles = ListedFiles(result);
        Assert.Single(listedFiles, file => file == d.ProjectPath);
        Assert.Single(listedFiles, file => file == Path.Combine(d.Directory, "D.cs"));
    }

    [Fact]
    public void ListDeploymentFiles_IncludesFilesFromProjectReferences()
    {
        using var lib = CreateProject()
            .WithFile("LibClass.cs", "public class LibClass {}")
            .WriteWithoutBuilding();
        using var app = CreateProject()
            .WithFile("AppClass.cs", "public class AppClass {}")
            .WithItem("ProjectReference", lib.ProjectPath);

        var result = ListDeploymentFiles(app);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        var listedFiles = ListedFiles(result);
        Assert.Contains(Path.Combine(app.Directory, "AppClass.cs"), listedFiles);
        Assert.Contains(Path.Combine(lib.Directory, "LibClass.cs"), listedFiles);
    }

    [Fact]
    public void ListDeploymentFiles_ReferenceWithoutBitwardenSdk_Fails()
    {
        using var app = CreateProject();
        var plainProjectPath = CreatePlainProject(app.Directory);
        app.WithItem("ProjectReference", plainProjectPath);

        var result = ListDeploymentFiles(app);

        Assert.False(result.Succeeded, result.GetConsoleLog());
        var error = Assert.Single(result.Errors);
        Assert.Equal("BW0028", error.Code);
        Assert.Equal(
            $"Test.csproj references projects that don't use Bitwarden.Server.Sdk, so their files can't be listed as deployment files: {plainProjectPath}. Add <Sdk Name=\"Bitwarden.Server.Sdk\" /> to each of them, and set <BitSdkPreset>light</BitSdkPreset> in libraries that don't need the SDK's packages.",
            error.Message);
    }

    [Fact]
    public void ListDeploymentFiles_TransitiveReferenceWithoutBitwardenSdk_Fails()
    {
        using var lib = CreateProject();
        var plainProjectPath = CreatePlainProject(lib.Directory);
        lib.WithItem("ProjectReference", plainProjectPath).WriteWithoutBuilding();
        using var app = CreateProject()
            .WithItem("ProjectReference", lib.ProjectPath);

        var result = ListDeploymentFiles(app);

        Assert.False(result.Succeeded, result.GetConsoleLog());
        var error = Assert.Single(result.Errors);
        Assert.Equal("BW0028", error.Code);
        Assert.Equal(
            $"Test.csproj references projects that don't use Bitwarden.Server.Sdk, so their files can't be listed as deployment files: {plainProjectPath}. Add <Sdk Name=\"Bitwarden.Server.Sdk\" /> to each of them, and set <BitSdkPreset>light</BitSdkPreset> in libraries that don't need the SDK's packages.",
            error.Message);
    }

    [Fact]
    public void ListDeploymentFiles_IncludesEmbeddedResources()
    {
        using var project = CreateProject()
            .WithFile("Strings.resx", "<root />")
            .WithItem("EmbeddedResource", "Strings.resx");

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.Contains(Path.Combine(project.Directory, "Strings.resx"), ListedFiles(result));
    }

    [Fact]
    public void ListDeploymentFiles_IncludesContentCopiedToOutput_ExcludesNever()
    {
        using var project = CreateProject()
            .WithFile("settings.json", "{}")
            .WithFile("template.txt", "template")
            .WithItem("Content", "settings.json", new Dictionary<string, string?>
            {
                { "CopyToOutputDirectory", "PreserveNewest" },
            })
            .WithItem("Content", "template.txt", new Dictionary<string, string?>
            {
                { "CopyToOutputDirectory", "Never" },
            });

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        var listedFiles = ListedFiles(result);
        Assert.Contains(Path.Combine(project.Directory, "settings.json"), listedFiles);
        Assert.DoesNotContain(Path.Combine(project.Directory, "template.txt"), listedFiles);
    }

    [Fact]
    public void ListDeploymentFiles_IncludesPublishedNoneItems()
    {
        using var project = CreateProject()
            .WithFile("published.txt", "x")
            .WithFile("copied-to-output.txt", "x")
            .WithFile("not-published.txt", "x")
            .WithFile("plain.txt", "x")
            .WithItem("None", "published.txt", new Dictionary<string, string?>
            {
                { "CopyToPublishDirectory", "PreserveNewest" },
            })
            .WithItem("None", "copied-to-output.txt", new Dictionary<string, string?>
            {
                { "CopyToOutputDirectory", "Always" },
            })
            .WithItem("None", "not-published.txt", new Dictionary<string, string?>
            {
                { "CopyToOutputDirectory", "PreserveNewest" },
                { "CopyToPublishDirectory", "Never" },
            });

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        var listedFiles = ListedFiles(result);
        Assert.Contains(Path.Combine(project.Directory, "published.txt"), listedFiles);
        Assert.Contains(Path.Combine(project.Directory, "copied-to-output.txt"), listedFiles);
        Assert.DoesNotContain(Path.Combine(project.Directory, "not-published.txt"), listedFiles);
        Assert.DoesNotContain(Path.Combine(project.Directory, "plain.txt"), listedFiles);
    }

    [Fact]
    public void ListDeploymentFiles_DefaultCopyToPublishDirectoryMetadataOff_ExcludesNoneCopiedOnlyToOutput()
    {
        using var project = CreateProject()
            .WithFile("copied-to-output.txt", "x")
            .WithProperty("DefaultCopyToPublishDirectoryMetadata", "false")
            .WithItem("None", "copied-to-output.txt", new Dictionary<string, string?>
            {
                { "CopyToOutputDirectory", "Always" },
            });

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.DoesNotContain(Path.Combine(project.Directory, "copied-to-output.txt"), ListedFiles(result));
    }

    [Fact]
    public void ListDeploymentFiles_IncludesLockFileWhenEnabled()
    {
        using var project = CreateProject()
            .WithFile("packages.lock.json", "{}")
            .WithProperty("RestorePackagesWithLockFile", "true");

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.Contains(Path.Combine(project.Directory, "packages.lock.json"), ListedFiles(result));
    }

    [Fact]
    public void ListDeploymentFiles_ExcludesLockFileWhenDisabled()
    {
        using var project = CreateProject()
            .WithFile("packages.lock.json", "{}");

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.DoesNotContain(Path.Combine(project.Directory, "packages.lock.json"), ListedFiles(result));
    }

    [Fact]
    public void ListDeploymentFiles_RespectsCustomLockFilePath()
    {
        using var project = CreateProject()
            .WithFile("custom.lock.json", "{}");
        var lockFilePath = Path.Combine(project.Directory, "custom.lock.json");
        project
            .WithProperty("RestorePackagesWithLockFile", "true")
            .WithProperty("NuGetLockFilePath", lockFilePath);

        var result = ListDeploymentFiles(project);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.Contains(lockFilePath, ListedFiles(result));
    }

    [Fact]
    public void WriteDeploymentFiles_WritesFileToDefaultPath()
    {
        using var project = CreateProject()
            .WithFile("MyClass.cs", "public class MyClass {}");

        var result = project.MsBuild(restore: false, ["WriteDeploymentFiles"]);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        var outputPath = Path.Combine(project.Directory, "obj", "deployment-files.txt");
        Assert.True(File.Exists(outputPath));
        var lines = File.ReadAllLines(outputPath);
        Assert.Contains(project.ProjectPath, lines);
        Assert.Contains(Path.Combine(project.Directory, "MyClass.cs"), lines);
    }

    [Fact]
    public void WriteDeploymentFiles_RespectsCustomOutputPath()
    {
        using var project = CreateProject();
        var outputPath = Path.Combine(project.Directory, "custom-output.txt");
        project.WithProperty("DeploymentFilesOutputPath", outputPath);

        var result = project.MsBuild(restore: false, ["WriteDeploymentFiles"]);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        Assert.True(File.Exists(outputPath));
    }

    [Fact]
    public void WriteDeploymentFiles_NoDuplicatesWithDiamondDependencies()
    {
        using var d = CreateProject()
            .WithFile("D.cs", "public class D {}")
            .WriteWithoutBuilding();
        using var b = CreateProject()
            .WithItem("ProjectReference", d.ProjectPath)
            .WriteWithoutBuilding();
        using var c = CreateProject()
            .WithItem("ProjectReference", d.ProjectPath)
            .WriteWithoutBuilding();
        using var a = CreateProject()
            .WithItem("ProjectReference", b.ProjectPath)
            .WithItem("ProjectReference", c.ProjectPath);
        var outputPath = Path.Combine(a.Directory, "deployment-files.txt");
        a.WithProperty("DeploymentFilesOutputPath", outputPath);

        var result = a.MsBuild(restore: false, ["WriteDeploymentFiles"]);

        Assert.True(result.Succeeded, result.GetConsoleLog());
        var lines = File.ReadAllLines(outputPath);
        Assert.Single(lines, line => line == d.ProjectPath);
        Assert.Single(lines, line => line == Path.Combine(d.Directory, "D.cs"));
    }

    private static TempDotNetProject CreateProject()
    {
        return new TempDotNetProject("Microsoft.NET.Sdk");
    }

    private static DotNetBuildResult ListDeploymentFiles(TempDotNetProject project)
    {
        return project.MsBuild(restore: false, ["ListDeploymentFiles"]);
    }

    // ListDeploymentFiles prints one path per line among the rest of the build output.
    private static List<string> ListedFiles(DotNetBuildResult result)
    {
        return result.Output
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
    }

    // A project that doesn't import Bitwarden.Server.Sdk, inside the given directory so it's cleaned up with it.
    private static string CreatePlainProject(string parentDirectory)
    {
        var directory = Path.Combine(parentDirectory, "PlainLib");
        Directory.CreateDirectory(directory);
        var projectPath = Path.Combine(directory, "PlainLib.csproj");
        File.WriteAllText(projectPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        return projectPath;
    }
}
