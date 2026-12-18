# Bitwarden.Server.Sdk

The Bitwarden Server SDK is built for quickly getting started building
a Bitwarden-flavored service. The entrypoint for using it is adding `UseBitwardenSdk()`
on your web application and configuring MSBuild properties to configure the features you
want.

The Bitwarden.Server.Sdk is consumed as a [MSBuild project SDK](https://learn.microsoft.com/en-us/visualstudio/msbuild/how-to-use-project-sdk?view=vs-2022)
but it is not intended to be consumed solely by itself and instead expected to be used alongside the
`Microsoft.NET.Sdk.Web` SDK. The most common way will be to import `<Sdk Name="Bitwarden.Server.Sdk" />`
right underneath the top level `<Project>` element in your `.csproj` file.

## Light preset

Libraries, source generators, and analyzer projects can use the SDK without any of its package
references by setting the light preset:

```xml
<PropertyGroup>
  <BitSdkPreset>light</BitSdkPreset>
</PropertyGroup>
```

The light preset:

- Turns every package feature off by default: Telemetry, Features, Authentication, Caching,
  Web Essentials, and Environment. Set any of the `BitInclude*` properties below to `true` to
  opt one back in.
- Doesn't add the `UseBitwardenSdk()` entrypoint, even in a `Microsoft.NET.Sdk.Web` project.
- Turns the SDK's [analyzers](#analyzers) on by default.
- Keeps the SDK's MSBuild targets and checks.

`light` is the only preset. Any other value fails the build with
[BW0029](https://github.com/bitwarden/dotnet-extensions/blob/main/docs/diagnostics.md#bw0029).

A `netstandard2.0` project, the usual target for source generators and analyzers, can use the light
preset without any other changes.

## Analyzers

The SDK includes Roslyn analyzers, such as
[BW0003](https://github.com/bitwarden/dotnet-extensions/blob/main/docs/diagnostics.md#bw0003). They're
on by default for the [light preset](#light-preset) and off otherwise. Turn them on or off with
`<BitIncludeAnalyzers>true</BitIncludeAnalyzers>` or `<BitIncludeAnalyzers>false</BitIncludeAnalyzers>`.

## Implicit usings

The SDK doesn't set `ImplicitUsings`, so your project decides. Set
`<ImplicitUsings>enable</ImplicitUsings>` in your project, or in a `Directory.Build.props` file,
to use implicit usings. The `UseBitwardenSdk()` entrypoint compiles either way.

## Telemetry

Enabled by default for executable projects (`OutputType=Exe`) and disabled by default otherwise.
Can be overridden using `<BitIncludeTelemetry>true</BitIncludeTelemetry>` or
`<BitIncludeTelemetry>false</BitIncludeTelemetry>` in your project file.

This feature automatically includes a suite of OpenTelemetry libraries and registers those services
into the `IServiceCollection`.

## Features

Enabled by default and able to be removed using `<BitIncludeFeatures>false</BitIncludeFeatures>` in
your project file.

This feature automatically includes the `Bitwarden.Server.Sdk.Features` library and when using the
`Microsoft.NET.Sdk.Web` SDK it will register the services in `UseBitwardenSdk()`. All considerations
of that package apply to this SDK.

## Authentication

Enabled by default for executable projects (`OutputType=Exe`) and disabled by default otherwise.
Can be overridden using `<BitIncludeAuthentication>true</BitIncludeAuthentication>` or
`<BitIncludeAuthentication>false</BitIncludeAuthentication>` in your project file.

This feature automatically includes the `Bitwarden.Server.Sdk.Authentication` library and when using
the `Microsoft.NET.Sdk.Web` SDK it will register Bitwarden style authentication in
`UseBitwardenSdk()`. All considerations of that package apply to this SDK.

## Web Essentials

Enabled by default for executable projects (`OutputType=Exe`) and disabled by default otherwise.
Can be overridden using `<BitIncludeWebEssentials>true</BitIncludeWebEssentials>` or
`<BitIncludeWebEssentials>false</BitIncludeWebEssentials>` in your project file.

This feature automatically includes the `Bitwarden.Server.Sdk.WebEssentials` library and registers
its services in `UseBitwardenSdk()`. All considerations of that package apply to this SDK.

To add the security headers middleware, call `UseSecurityHeaders()` on your application builder:

```csharp
app.UseSecurityHeaders();
```

## Environment

Enabled by default for all project types. Can be disabled using
`<BitIncludeEnvironment>false</BitIncludeEnvironment>` in your project file.

This feature automatically includes the `Bitwarden.Server.Sdk.Environment` library and registers
`IBitwardenEnvironment` in `UseBitwardenSdk()`. `IBitwardenEnvironment` exposes the application
version, Git hash, and self-host details.

Note that `Bitwarden.Server.Sdk.Features` and `Bitwarden.Server.Sdk.WebEssentials` both depend on
this package internally, so disabling `BitIncludeEnvironment` while either of those is enabled will
produce a build warning.

If your service can run in a self-hosted configuration, configure `SelfHostDetails` after calling
`UseBitwardenSdk()`:

```csharp
using Bitwarden.Server.Sdk.Environment.Setup;

builder.Services.AddOptions<SelfHostDetails>()
    .Configure<IConfiguration>((details, config) =>
    {
        if (config.GetValue<bool>("globalSettings:selfHosted"))
            details.MakeSelfHost(config["globalSettings:selfHostFlavor"] ?? "unknown");
        else
            details.MakeCloud();
    });
```

## Deployment Files

The SDK provides two MSBuild targets for producing a list of every file whose change should
trigger a new deployment of the project — its source files, resources, content, referenced
project files, and NuGet lock file. This list is useful in CI to decide whether a PR actually
needs a release.

### Targets

**`ListDeploymentFiles`** prints one absolute path per line to the MSBuild console:

```
dotnet msbuild -t:ListDeploymentFiles -v:m
```

**`WriteDeploymentFiles`** writes the same list to disk so CI scripts can consume it without
parsing build output. The default output path is `obj/deployment-files.txt` and can be
overridden with `DeploymentFilesOutputPath`. A relative path is resolved against the project's
directory, not the directory you run `dotnet msbuild` from, so pass an absolute path when a
script expects the file somewhere else:

```
dotnet msbuild -t:WriteDeploymentFiles
dotnet msbuild -t:WriteDeploymentFiles -p:DeploymentFilesOutputPath=/tmp/deployment-files.txt
```

### What is included

The following are included automatically:

- The `.csproj` file of each project
- All `@(Compile)` items (`.cs` source files)
- All `@(EmbeddedResource)` items
- All `@(Content)` items where `CopyToOutputDirectory` is not `Never`
- All `@(None)` items copied to the publish directory: `CopyToPublishDirectory` is `Always`,
  `PreserveNewest` or `IfDifferent`, or isn't set and `CopyToOutputDirectory` is one of those
- `packages.lock.json` when `RestorePackagesWithLockFile` is `true`
- All of the above from transitively referenced projects

Every referenced project must also use `Bitwarden.Server.Sdk`, because only projects that use it
can list their files. If a project references one that doesn't, both targets fail with
[BW0028](https://github.com/bitwarden/dotnet-extensions/blob/main/docs/diagnostics.md#bw0028)
instead of leaving that project's files out of the list. Libraries, source generators and analyzer
projects can use the SDK with the [light preset](#light-preset), which adds no package references.

To manually include additional files — such as SQL migration scripts, Dockerfiles, or
configuration templates — add them to the `BitDeploymentInput` item group:

```xml
<ItemGroup>
  <BitDeploymentInput Include="Dockerfile" />
  <BitDeploymentInput Include="migrations/**/*.sql" />
</ItemGroup>
```

To list every item of a type, include the item type. MSBuild evaluates items in order, so put
this after the items it reads. This example lists gRPC `.proto` files and source generator
inputs:

```xml
<ItemGroup>
  <BitDeploymentInput Include="@(Protobuf)" />
  <BitDeploymentInput Include="@(AdditionalFiles)" />
</ItemGroup>
```

Files the project imports, such as `Directory.Build.props`, `Directory.Build.targets`,
`Directory.Packages.props`, and the `msbuild-sdks` versions in `global.json`, aren't listed.
A package change made in them shows up as a change to `packages.lock.json`, so turn on
`RestorePackagesWithLockFile`. If one of them also changes the build in another way, for
example by setting a compiler property, add it with `BitDeploymentInput`:

```xml
<ItemGroup>
  <BitDeploymentInput Include="$(DirectoryBuildPropsPath)" />
</ItemGroup>
```

### CI usage

The following GitHub Actions job uses `WriteDeploymentFiles` to gate a release on whether
any deployment-relevant file was changed in the PR:

```yaml
jobs:
  check-deployment:
    runs-on: ubuntu-latest
    outputs:
      needs-release: ${{ steps.check.outputs.needs-release }}
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0

      - uses: actions/setup-dotnet@v4

      - name: Write deployment files
        run: |
          dotnet msbuild src/MyService/MyService.csproj \
            -t:WriteDeploymentFiles \
            -p:DeploymentFilesOutputPath=$GITHUB_WORKSPACE/deployment-files.txt \
            --nologo -v:q

      - name: Check for overlap with PR changes
        id: check
        run: |
          git diff --name-only origin/${{ github.base_ref }}...HEAD \
            | sed "s|^|$GITHUB_WORKSPACE/|" \
            > changed-files.txt

          git diff --name-only --diff-filter=D origin/${{ github.base_ref }}...HEAD \
            | sed "s|^|$GITHUB_WORKSPACE/|" \
            > deleted-files.txt

          sed -n 's|/[^/]*\.csproj$|/|p' deployment-files.txt > project-directories.txt

          if grep -qxFf deployment-files.txt changed-files.txt \
            || grep -qFf project-directories.txt deleted-files.txt; then
            echo "needs-release=true" >> $GITHUB_OUTPUT
          else
            echo "needs-release=false" >> $GITHUB_OUTPUT
          fi
```

The `sed` steps convert `git diff`'s repo-relative paths to absolute paths so they can be
compared against the absolute paths written by `WriteDeploymentFiles`. `grep -xFf` does
exact whole-line fixed-string matching, so partial path matches cannot produce false
positives.

`deployment-files.txt` is built from the PR's head, so it can't list a file the PR deletes.
The job treats any file deleted inside the directory of a listed project as a change, which
catches deleted source files, resources, and content. A deleted `BitDeploymentInput` file
outside every project directory still isn't caught.

## Aspire Integration

Disabled by default and able to be enabled using `<BitAspireIntegration>enabled</BitAspireIntegration>`
in your project file.

This feature adds service discovery support via `Microsoft.Extensions.ServiceDiscovery`, registering
it into the `IServiceCollection` and configuring it as the default for all `HttpClient` instances.
When telemetry is also enabled, OTLP log exporting is configured with formatted messages and scopes
included.

This is primarily useful for local development with .NET Aspire. To enable it only in debug builds:

```xml
<BitAspireIntegration Condition="'$(Configuration)' == 'Debug'">enabled</BitAspireIntegration>
```
