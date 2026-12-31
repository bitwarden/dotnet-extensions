# migration-tester

A .NET tool that runs `Bitwarden.Server.Sdk.Database.Testing` migration test snippets locally and in CI:
a **base** snippet built from the code before a change, then the change's migrations, then a **head**
snippet built from the code after it. See that package for how to write the snippets.

## Installation

```bash
dotnet tool install -g Bitwarden.Server.Sdk.Database.Testing.Tool --prerelease
```

Only prereleases are published so far, so `--prerelease` (or a `--version`) is needed until the first
release.

## Commands

### `setup [ref] [--base <ref>] [--repo <path>]`

Creates a temp working directory and checks out the repository twice in it, as `base/` and `head/`, each
a detached git worktree. Writes a stub snippet into each, then prints the working directory.

```bash
# From your branch: your current commit as head, against the default branch as base
migration-tester setup

# Name either side explicitly, from any checkout
migration-tester setup origin/feature/my-migration --base origin/main

# Point at a repository in another directory
migration-tester setup --repo ../server origin/feature/my-migration
```

| Argument/Option | Default | Description |
|-----------------|---------|-------------|
| `ref` | `HEAD` | Git ref to check out as head, the code after the change |
| `--base` | `origin/HEAD` | Git ref to check out as base, the code before the change |
| `--repo` | current directory | Path to the repository |

`origin/HEAD` is the remote's default branch, which `git clone` records. If a repository doesn't have it,
set it with `git remote set-head origin --auto`, or pass `--base`.

Both sides are checked out from commits, so uncommitted changes aren't included: commit them first, or
check out a ref that has them. Nothing is written into the repository's own working tree; git records the
two worktrees until `cleanup` removes them.

### `cleanup [--working-dir <path>]`

Removes a working directory made by `setup`, and its worktrees from the repository. A directory `setup`
didn't make is left alone.

### `parse [--working-dir <path>] [comment]`

Extracts the C# snippets from a GitHub PR comment and writes them to `head/_migration_tester.cs` and
`base/_migration_tester.cs`. One `csharp` block runs on both sides; with two, the first is head and the
second is base.

```bash
# Read comment from stdin
echo "$COMMENT" | migration-tester parse --working-dir $WORKDIR

# Pass comment directly
migration-tester parse --working-dir $WORKDIR "$COMMENT"
```

### `build [--working-dir <path>]`

Compiles both snippets without running them, to catch compilation errors quickly. `run` builds them too,
so this is optional.

### `run [--provider <provider>] [--database <name>] [--working-dir <path>]`

Builds the snippets, then runs them against one database, and writes a GitHub-flavored Markdown comment
to stdout: each snippet's console output, and the data base passed to head.

```bash
migration-tester run --provider PostgreSql
```

| Option | Description |
|--------|-------------|
| `--working-dir` | Path printed by `setup`; defaults to the current directory |
| `--provider` | Run against the enabled database for `SqlServer`, `PostgreSql`, `MySql` or `Sqlite`. May be left out when only one database is enabled |
| `--database` | Run against the database with this `Name`, for a provider listed more than once, such as `MariaDb` |

Each snippet migrates the database itself: its `Create` migrates every schema registered in it, with
that checkout's code, before returning. So base migrates with the code from before the change, and head
applies the change's migrations with the code from after it.

```mermaid
sequenceDiagram
    participant Tester as Migration tester
    participant Base as Base snippet (code before the change)
    participant Head as Head snippet (code after the change)
    participant Db as Test database

    Tester->>Db: Pick the configured database, or create one
    Tester->>Base: Run
    Base->>Db: Migrate with the code before the change
    Base->>Db: Write data
    Base->>Tester: Output, through the data file
    Tester->>Head: Run, with base's output as Input
    Head->>Db: Apply the change's migrations
    Head->>Db: Check the data survived
    Head->>Tester: Console output
    Tester->>Tester: Write the comment
```

## Choosing the database

`run` reads the same `Databases` section as `TestDatabases` in `Bitwarden.Server.Sdk.Database.Testing`, from `config.json` in the working directory
and then from `BW_TEST_` environment variables:

```json
{
  "Databases": [
    { "Type": "PostgreSql", "ConnectionString": "Host=localhost;Database=orders;Username=postgres;Password=…" },
    { "Type": "SqlServer" }
  ]
}
```

An enabled database with no connection string is created for the run: a container, which needs Docker, or
a temporary file for SQLite. It is removed when the tool exits.

Both snippets are handed the database in environment variables:

| Variable | Value |
|----------|-------|
| `BW_MIGRATION_TEST_PROVIDER` | The provider, such as `PostgreSql` |
| `BW_MIGRATION_TEST_CONNECTION_STRING` | The connection string |

Snippets pick these up through `Create`, which points every schema's `DatabaseOptions` at the database.
The snippets also get `BW_MIGRATION_TEST_DATA`, the file base's `Output` is written to and head's `Input`
is read from, so neither snippet's console output gets in the way. A connection string from a container
names a database, `bwtest` for SQL Server, so both snippets use the same one.

## Local workflow

```bash
# Set up head and base checkouts; capture the working directory
WORKDIR=$(migration-tester setup --repo path/to/server origin/feature/my-migration)

# Write your test snippets in $WORKDIR, and the databases in $WORKDIR/config.json, then run.
# run builds the snippets first, so edits since the last build are picked up.
migration-tester run --working-dir $WORKDIR --provider Sqlite

# When you're done
migration-tester cleanup --working-dir $WORKDIR
```

## CI workflow

`run`'s output is a Markdown comment ready to post on the pull request. This workflow runs when someone
comments `/migration-test` on a pull request, followed by the snippets:

```yaml
name: Migration test

on:
  issue_comment:
    types: [created]

permissions: {}

jobs:
  test:
    # Comments run code, so only from people who can already push it.
    if: >-
      github.event.issue.pull_request &&
      startsWith(github.event.comment.body, '/migration-test') &&
      contains(fromJSON('["OWNER", "MEMBER", "COLLABORATOR"]'), github.event.comment.author_association)
    runs-on: ubuntu-latest
    permissions:
      contents: read
      pull-requests: read
    env:
      BW_TEST_Databases__0__Type: PostgreSql
      BW_TEST_Databases__1__Type: MySql
    steps:
      # A comment event carries no refs, so ask for the pull request's.
      - name: Find the pull request's commits
        id: pr
        env:
          GH_TOKEN: ${{ github.token }}
          PR: ${{ github.event.issue.number }}
        run: |
          gh pr view "$PR" --repo "$GITHUB_REPOSITORY" --json baseRefOid,headRefOid \
            --jq '"base=\(.baseRefOid)\nhead=\(.headRefOid)"' >> "$GITHUB_OUTPUT"

      - name: Check out base
        uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
        with:
          ref: ${{ steps.pr.outputs.base }}
          path: base
          persist-credentials: false

      - name: Check out head
        uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
        with:
          ref: ${{ steps.pr.outputs.head }}
          path: head
          persist-credentials: false

      - uses: actions/setup-dotnet@a98b56852c35b8e3190ac28c8c2271da59106c68 # v6.0.0
        with:
          dotnet-version: 10.0.x

      - name: Install migration-tester
        # Pinned, like the actions, so a new release can't change what this job runs.
        run: dotnet tool install -g Bitwarden.Server.Sdk.Database.Testing.Tool --version 0.1.0-alpha.1

      - name: Parse snippets
        env:
          COMMENT: ${{ github.event.comment.body }}
        run: migration-tester parse "$COMMENT"

      # Every provider runs even when one fails; the step fails afterwards if any did.
      - name: Test
        run: |
          status=0
          for provider in PostgreSql MySql; do
            printf '## %s\n\n' "$provider" >> comment.md
            migration-tester run --provider "$provider" >> comment.md || status=1
            printf '\n' >> comment.md
          done
          exit $status

      - uses: actions/upload-artifact@bbbca2ddaa5d8feaa63e36b76fdaad77386f024f # v7.0.0
        if: always()
        with:
          name: migration-test-comment
          path: comment.md

  # Posts from a job that runs none of the pull request's code.
  comment:
    needs: test
    if: always() && needs.test.result != 'skipped'
    runs-on: ubuntu-latest
    permissions:
      pull-requests: write
    steps:
      - uses: actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333 # v8.0.2
        with:
          name: migration-test-comment

      - name: Post the results
        env:
          GH_TOKEN: ${{ github.token }}
          PR: ${{ github.event.issue.number }}
        run: gh pr comment "$PR" --repo "$GITHUB_REPOSITORY" --body-file comment.md
```

The databases have no connection strings, so each `run` starts its own container. To use service
containers instead, give each entry a `ConnectionString`.

### Running code from comments safely

A migration test runs the snippets in the comment *and* the pull request's code, so the workflow guards
both:

- **Who can trigger it.** Only comments from owners, members and collaborators run anything. Anyone else
  could otherwise run code in your CI by commenting.
- **What the comment shows.** `run` replaces the database's connection string with `***` in everything
  it puts in the comment, and, for a configured database, its password on its own as well, so an
  exception that echoes them can't publish credentials. A database created for the run keeps its
  password: it's a container default such as `postgres`, which isn't a secret and would otherwise turn
  every `postgres` in the output into `***`. Each code block's fence is longer than any run of backticks in its content, so output
  can't close it early and inject Markdown into the comment.
- **Which code runs.** The head checkout is the pull request's head when the job starts. For a pull
  request from a fork, whoever comments is vouching for that code, so read it first. A push between the
  comment and the job starting is tested too.
- **What that code can reach.** The test job's token can only read, and checkouts don't keep it, so
  neither the snippets nor the pull request's code can write to the repository. Posting the comment needs
  write access, so a separate job does it, and that job runs none of the pull request's code.
- **Where the comment goes.** The comment body reaches `parse` through an environment variable, never
  pasted into the script, so it can't inject shell commands.

Actions are pinned by commit SHA, with the version in a comment, so a moved tag can't change what runs
in a job that holds a write token.

`issue_comment` workflows always run the version in the default branch, so a pull request can't change
these guards for its own run.
