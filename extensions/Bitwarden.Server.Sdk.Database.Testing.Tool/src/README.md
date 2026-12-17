# Bitwarden.Server.Sdk.Database.Testing.Tool

Developer notes. Consumer documentation is in [PACKAGE.md](PACKAGE.md).

The `migration-tester` dotnet tool. It is a separate package from `Bitwarden.Server.Sdk.Database.Testing`
because a tool package can't also be a library. It picks and creates its database through that package's
public `TestDatabases` API, so the tool and database tests always agree on what `Databases` means. Only the
environment variable names and the `BW_TEST_` prefix are shared through `InternalsVisibleTo`.

## How a run fits together

1. `setup` makes a working directory holding `base/` and `head/`, each a detached worktree of the
   repository at the ref given for it, with a snippet stub in each. It writes `.migration-tester`, naming
   the repository, which `cleanup` requires before it removes anything. Neither side is the user's own
   checkout, so snippets never land in their working tree. A failed `setup` removes whatever it had
   made. The stubs reference
   `Bitwarden.Server.Sdk.Database.Testing` at the version bundled in the tool.
2. `parse` replaces the stubs with the `csharp` blocks of a PR comment.
3. `build` compiles each snippet with `dotnet build`, passing `BitMigrationTestSide` so the package's
   build targets compile in the matching `Create`.
4. `run` picks a database and builds both snippets, as `build` does. It then runs the base snippet and
   the head snippet. It starts no other process: each snippet's `Create` migrates the database with its
   own checkout's code, through the schemas' keyed `IDatabaseMigrator`s.
   - Both snippets get the database through `BW_MIGRATION_TEST_PROVIDER` and
     `BW_MIGRATION_TEST_CONNECTION_STRING`.
   - Data passes from base to head through the file named by `BW_MIGRATION_TEST_DATA`. `run` deletes it
     before base starts, so head can't read an earlier run's data.
   - Snippets get `BW_MIGRATION_TEST_WORKING_DIR`, so both read the working directory's `config.json`,
     wherever their checkouts really live. In CI the checkouts are plain directories, and could be links.
   - Snippets get an empty stdin. The tool's stdout carries only the comment.
   - Everything put in the comment goes through `ConnectionStringRedactor`, which replaces the database's
     connection string with `***`, and for a configured database its password on its own too. A created
     database's password is a throwaway container default, common in output, so it's left alone. Each block is fenced one backtick longer
     than the longest run in its content.
5. `cleanup` removes both worktrees through git, then the working directory.

```mermaid
sequenceDiagram
    participant Dev as Developer or CI job
    participant Tester as Migration tester
    participant Repo as Repository
    participant Base as Base snippet process
    participant Head as Head snippet process

    Dev->>Tester: setup [head, default HEAD] [--base, default origin/HEAD]
    Tester->>Repo: Add base/ and head/ worktrees
    Dev->>Tester: run --provider <provider> or --database <name>
    Tester->>Tester: Build both snippets, pick or create the database
    Tester->>Base: dotnet run, with the database and data file in its environment
    Base->>Base: Create migrates, then the snippet writes data and Output
    Tester->>Head: dotnet run, with the same environment
    Head->>Head: Create reads Input and migrates, then the snippet checks the data
    Tester->>Dev: Markdown comment on stdout
    Dev->>Tester: cleanup
    Tester->>Repo: Remove both worktrees
```

## Testing

```bash
dotnet run --project ../tests/Bitwarden.Server.Sdk.Database.Testing.Tool.Tests
```
