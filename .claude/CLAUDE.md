# Bitwarden .NET Extensions - Claude Instructions

## Repository Overview

This is the **Bitwarden .NET Extensions** repository, containing shared .NET libraries and extensions for Bitwarden's server-oriented projects. The repository provides reusable SDK components, authentication, configuration management, feature flag systems, and more for .NET applications.

## Package Structure Convention

Each package follows a consistent folder structure:

-   `extensions/[PackageName]/src/` - Main source code and .csproj file
-   `extensions/[PackageName]/tests/` - Unit/integration tests
-   `extensions/[PackageName]/examples/` - Example projects (optional)
-   `extensions/[PackageName]/perf/` - Performance benchmarks (optional)

## Key Packages

See the [README.md](README.md) for detailed information about each package. Main packages include:

-   **Bitwarden.Extensions.Configuration** - Configuration integration
-   **Bitwarden.Server.Sdk** - Main SDK for building Bitwarden services

## Testing Standards

### Test Framework

-   **xUnit.v3**
-   **Microsoft.Testing.Extensions.CodeCoverage** for code coverage

### Additional Test Tools

-   `NSubstitute` for mocking
-   `Microsoft.AspNetCore.TestHost` for integration tests
-   `Testcontainers` for container-based tests
-   `MSBuild.ProjectCreation` for MSBuild testing

### Test Project Structure

-   Test projects are in `tests/` subfolder of each extension
-   Test projects use exact version pinning: `Version="[X.Y.Z]"`
-   `<Using Include="Xunit" />` for global xUnit usings

## Code Style and Conventions

### C# Language Features

-   You must follow all code-formatting and naming conventions defined in [`.editorconfig`](/.editorconfig)
-   **Implicit usings enabled** - Common namespaces automatically included
-   **Nullable reference types enabled** - All projects use `<Nullable>enable</Nullable>`
-   File-scoped namespaces preferred (modern C# style)

### Project References

-   Use relative paths for project references within the solution
-   Example: `<ProjectReference Include="..\..\Bitwarden.Core\src\Bitwarden.Core.csproj" />`

### Naming Conventions

-   Packages prefixed with `Bitwarden.` (e.g., `Bitwarden.Core`, `Bitwarden.Server.Sdk`)
-   Test projects suffixed with `.Tests` or `.IntegrationTests`
-   Example projects in `examples/` subfolder
-   Performance benchmarks suffixed with `.Microbenchmarks`

## Release Process

### Branch Strategy

-   Main development on `main` branch
-   Release branches: `release/[Package]/X.Y` (major.minor only)
-   Version bumps happen automatically via workflows

### Workflow Files

-   `.github/workflows/start-release.yml` - Start a new release
-   `.github/workflows/prerelease.yml` - Create prereleases (alpha, beta, rc) to NuGet
-   `.github/workflows/release.yml` - Full release to NuGet

### Version Bumping

-   **Automatic**: Minor and patch versions via workflows
-   **Manual**: Major versions and prerelease label changes (alpha → beta → rc)
-   Prerelease format: `X.Y.Z-[label].[iteration]` (e.g., `1.1.0-beta.2`)

### New Package Setup

1. Create folder: `extensions/[PackageId]/src/`
2. Add versioning properties to `.csproj`
3. Add package ID to `start-release.yml` workflow inputs
4. Create `PACKAGE.md` file in source root for documentation for consumers of the package
5. Create `README.md` file in source root for documentation for developers of the package

## Development Guidelines

-   Once a change to a package's code is complete and its tests pass, and never partway through, read the package's `src/PACKAGE.md`, `src/README.md` and any other Markdown docs it has, diagrams included, against the change and correct anything it made untrue, before the change is committed.

### When Adding New Features

1. **Add XML documentation**: All public APIs require XML docs (`<GenerateDocumentationFile>true</GenerateDocumentationFile>`)
2. **Write tests**: Unit tests required, integration tests for complex features
3. **Update PACKAGE**: Update the package's consumer docs: its `src/PACKAGE.md`, or for Bitwarden.Core and Bitwarden.Extensions.Configuration, which pack `src/README.md` as their NuGet readme, that file

### XML docs and code comments

-   An XML doc says what the member does for its caller: what it returns, what it refuses and when. Keep it accurate and short. A doc that is wrong, or longer than a caller needs, is a defect.
-   Describe each type in a short XML `<summary>`, not in a table in a README. (#493)
-   Prefer code that needs no `//` comment: a clearer name, a smaller method, a well-named constant.
-   Behavior a consumer relies on goes in PACKAGE.md, and design a maintainer needs goes in README.md, not in a comment.
-   When to write a comment at all, and keeping comments and XML docs true after a change, are under Lessons from Code Review.

### When Working with Configuration

-   Secrets integration in `Bitwarden.Extensions.Configuration`
-   Parallel loading supported via `ParallelSecretLoader`
-   Custom configuration sources follow .NET Core patterns

### When Adding Dependencies

-   Pin exact versions using bracket notation: `[X.Y.Z]` in test projects
-   Do not pin exact versions in packable projects
-   A new dependency needs a Dependency Review and team agreement before the pull request. See [Dependencies](#dependencies) under Lessons from Code Review.

## Lessons from Code Review

Reviewers raised each of these on a pull request. Check every change against them before opening or updating a pull request, so no reviewer has to raise one twice.

### Code

-   Brace every `if`, `else`, `for`, `foreach`, `while`, `do`, `using`, `lock` and `fixed` body, even a single `return` or `continue`. `.editorconfig` enforces this, and CI's `dotnet format --verify-no-changes` fails without it. (#493)
-   Don't add a parameter that every caller sets to the same value as another parameter. Use the existing one, and add a new one only when a caller passes something different. (#493)
-   Put each top-level type in its own file, named for it. Nested private types can stay. (#493)
-   Don't give a base type the same name as the type that implements it. If every member of an abstract class is abstract, make it an interface. (#493)
-   Write a code comment only to say why the code does what it does, or what the code can't show: a constraint, a threat, a runtime behaviour it relies on. Leave a code comment out when it only restates the next line or the name of the thing it describes. An XML doc says what a member does for its caller, and every public API needs one, even when the name already says it. (#493, #388)
-   When a change alters what code does, correct or delete every comment and XML doc that described the old behaviour, in src and tests, in the same commit. Search for the types, members and terms the change renamed or removed to find them, and read each comment in the files you touched before committing. (#388)
-   A parser that claims to be strict refuses everything the underlying BCL parser also accepts: whitespace, sign and hex prefixes, braces, leading zeros, legacy forms. When a reviewer finds one parser too loose, check every parser in the change for the same thing, not only the one named. (#380)
-   After moving or deleting code, remove any `PackageReference` that is no longer used, in src and tests, and commit the updated lock files. (#380)
-   Keep state that belongs to one async flow in an `AsyncLocal`, never in a field of an object that flows share. A task started inside a scope holds the same object as its parent, so a write on one flow moves them all. Hold an immutable value and replace `.Value`: mutating an object the `AsyncLocal` points at shares it just as widely. (#380)
-   Order a type's members by kind, then access: constants, fields, constructors, properties, then methods, each group public before internal before private. (#413)
-   Name every variable for what it holds, loop indexes and lambda parameters included: `patternIndex`, not `p`. (#413)
-   Read whether a host is self-hosted, and anything else `IBitwardenEnvironment` answers, from `IBitwardenEnvironment`, never from a raw configuration key, so one host can't hold two answers. (#413)
-   Put every error code and title a package writes in `Bitwarden.Server.Sdk.Errors`' `ErrorCodes` and `ErrorTitles` catalog, not in a constant of its own. (#413)
-   Put a type in the package that reads it, not in a shared package where it might be useful. Leave out a type nothing reads yet. Once a package is published, its types and their namespace are public API, and moving or removing one is a breaking change. (#403)
-   Make a value every use must supply a constructor argument, so the compiler requires it, and refuse a value that is out of range in the constructor. A declaration checked only when a request first uses it fails in production instead of at build time. (#403)
-   Keep a default implementation `internal`, and register it from an `Add*()` method with `TryAdd`, so a service can still supply its own. Then a change to the default's constructor stays inside its package. Make public only the interface that services implement or call. (#403)

### Tests

-   For theory cases holding code, SQL or other long strings, use a `TheoryData` class with `[ClassData]`, not `[InlineData]`. Name each case with a `TheoryDataRow` whose `TestDisplayName` says what it is, and lay out long code in a raw string literal. Prefer `TestDisplayName` over a description passed as a value: a value the test never uses is xUnit1026, which this repo builds as an error. Keep `[InlineData]` for short values such as numbers, names or one-word strings. (#514)

    ```csharp
    public sealed class DroppedColumns : TheoryData<string, int>
    {
        public DroppedColumns()
        {
            Add(new TheoryDataRow<string, int>(
                """
                ALTER TABLE [Items]
                    DROP COLUMN [Legacy];
                """,
                1) { TestDisplayName = "Dropping a column" });
        }
    }
    ```

-   Give each branch and each lookup-table row a case where only that branch decides the outcome, and assert the full message text, not only an id. Check that each test actually reaches the state its name claims. (#514, #380)
-   Pin every test container image by digest, with its version in a comment: `"rabbitmq@sha256:…"; // 4.4.1`. When a package has a shared definition of an image, use it. (#493)

### Dependencies

-   A new dependency of any kind, including a container image or a broker used only in CI, needs a Dependency Review (a VULN ticket with AppSec sign-off) and team agreement before the pull request. Keep it in its own pull request, with nothing else depending on it. (#489)

### Documentation and pull requests

-   Write messages, diagnostics and summaries in short, plain sentences that name the exact operation and object and say how to fix the problem. Spell out abbreviations and units: "s (seconds)", not "s". (#514, #413)
-   Every pull request has a Jira work item saying, in a human voice, why the change is needed and which problems it prevents. Automated dependency updates, such as Renovate's, don't need one. (#514, #526)
-   Keep the pull request description short at first glance, with detail in `<details>` blocks. Keep any AI-assisted review section to a line or two: it distracts the reviewer agents that read the description later. (#514, #493)

### Adding and removing a lesson

When a human reviewer's comment applies beyond the pull request it was made on, record it in its own pull request. If a tool can check it, enforce it in `.editorconfig`, an analyzer or CI, and list it here too when knowing it up front saves a failing CI run. Otherwise, add it to this section.

End each lesson with the pull requests it came from, such as `(#514)`. This section loads into every session, so remove a lesson when the code it guards is gone or a newer lesson replaces it. Remove a lesson a tool enforces once knowing it up front no longer saves a failing CI run.

## Important Notes

### Security

-   See SECURITY.md for security policy
-   Authentication components handle sensitive JWT tokens
-   Secrets integration loads sensitive configuration

### No hand-built crypto

-   Make and check tokens, signatures, key formats and encrypted formats (JWT, JWS, JWE, JWK, COSE, EncString) with the library this repository already uses: `Microsoft.IdentityModel` for JWTs and JWKs, `Bitwarden.Core` for EncStrings. Never compose one by hand from `System.Security.Cryptography` primitives, even when the result would be correct and the library would add a dependency, unless the owning team agrees (below).
-   Hashing, keyed digests (HMAC) and key derivation are crypto too. Use the Key Management packages that provide them: `Bitwarden.Server.Sdk.CryptoPrimitives` for keyed digests such as cache keys, and `Bitwarden.Server.Sdk.PasswordHashing` for password hashes. Anything they don't cover needs the owning team's agreement, like any other hand-built crypto. `Bitwarden.Core`'s own implementation of the EncString format is not hand-built crypto. Tests may build malformed tokens by hand.
-   Key Management (`@bitwarden/team-key-management-dev`) owns cryptography in this repository; team-auth owns authentication and tokens.
-   Hand-building one anyway needs the owning team's agreement first. Record it in a comment on the code that says what it does, why no library serves it, and which team agreed where (an ADR, a decision or a pull request).
-   A pull request that adds or changes hand-built crypto is blocked until a human has reviewed that code and commented on the pull request about it, even when the code carries an agreement comment. A Claude review that finds it reports it as a critical finding, and does not count as that human review.
-   For work on authentication, tokens or crypto, agree the design and the library with the owning team before writing code.
-   When code deliberately avoids a library the repository already has, say why in one line in the pull request description.

### Documentation Generation

-   XML documentation files generated for all packable projects
-   Embedded source for better debugging experience
-   PublishRepositoryUrl enabled for source link

## Troubleshooting

### Build Errors

-   Ensure the SDK version in `global.json` is installed (check with `dotnet --version`; install it with `dotnetup sdk install`, see [README.md](../README.md))
-   Run `dotnet restore` to ensure all dependencies downloaded

### Test Failures

-   Ensure Testcontainers is working if running integration tests
-   Check that test projects reference correct project versions
-   Verify xUnit test discovery is working

### Package Reference Issues

-   Check transitive dependencies don't conflict
-   Ensure project references use relative paths correctly

## Editor Configuration

-   `.editorconfig` file present for consistent formatting
-   IDE: JetBrains Rider compatible (`.idea` folder present)
-   Visual Studio 2022 compatible (solution format v17)
