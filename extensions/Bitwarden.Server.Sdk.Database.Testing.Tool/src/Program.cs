using System.CommandLine;
using Bitwarden.Server.Sdk.Database;
using Bitwarden.Server.Sdk.Database.Testing.Tool.Commands;

var rootCommand = new RootCommand("Bitwarden migration tester");

var workingDirOption = new Option<string>("--working-dir")
{
    Description = "Path to the migration-tester working directory; defaults to the current directory",
    DefaultValueFactory = _ => Directory.GetCurrentDirectory(),
};

// setup -----------------------------------------------------------------------

var refArgument = new Argument<string>("ref")
{
    Description = "Git ref to check out as head, the code after the change; defaults to the current commit",
    DefaultValueFactory = _ => "HEAD",
};

var baseOption = new Option<string>("--base")
{
    Description = "Git ref to check out as base, the code before the change; defaults to the remote's default branch",
    DefaultValueFactory = _ => "origin/HEAD",
};

var repoOption = new Option<string>("--repo")
{
    Description = "Path to the repository; defaults to the current directory",
    DefaultValueFactory = _ => Directory.GetCurrentDirectory(),
};

var setupCommand = new Command("setup", "Create a working directory with base/ and head/ checked out as worktrees of the repository")
{
    refArgument,
    baseOption,
    repoOption,
};
setupCommand.SetAction(async parseResult =>
{
    var tempDir = await SetupCommand.RunAsync(
        parseResult.GetValue(refArgument)!,
        parseResult.GetValue(baseOption)!,
        parseResult.GetValue(repoOption)!);
    Console.WriteLine(tempDir);
});
rootCommand.Subcommands.Add(setupCommand);

// parse -----------------------------------------------------------------------

var commentArgument = new Argument<string?>("comment")
{
    Description = "GitHub PR comment markdown (reads from stdin if omitted)",
    DefaultValueFactory = _ => null,
};

var parseCommand = new Command("parse", "Extract snippets from a GitHub PR comment and write them to head/ and base/")
{
    commentArgument,
    workingDirOption,
};
parseCommand.SetAction(parseResult =>
    ParseCommand.Run(parseResult.GetValue(commentArgument), parseResult.GetValue(workingDirOption)!));
rootCommand.Subcommands.Add(parseCommand);

// build -----------------------------------------------------------------------

var buildCommand = new Command("build", "Build the migration test snippets without running them")
{
    workingDirOption,
};
buildCommand.SetAction(parseResult => BuildCommand.ExecuteAsync(parseResult.GetValue(workingDirOption)!));
rootCommand.Subcommands.Add(buildCommand);

// run -------------------------------------------------------------------------

var providerOption = new Option<DatabaseProvider?>("--provider")
{
    Description = "Run against the enabled database for this provider; may be omitted when only one is enabled",
};

var databaseOption = new Option<string?>("--database")
{
    Description = "Run against the database under Databases with this Name, for a provider with several entries",
};

var runCommand = new Command("run", "Build and run the migration test snippets")
{
    workingDirOption,
    providerOption,
    databaseOption,
};
runCommand.SetAction(parseResult => RunCommand.ExecuteAsync(
    parseResult.GetValue(workingDirOption)!,
    parseResult.GetValue(providerOption),
    parseResult.GetValue(databaseOption)));
rootCommand.Subcommands.Add(runCommand);

// cleanup ---------------------------------------------------------------------

var cleanupCommand = new Command("cleanup", "Remove a working directory made by setup, and its worktrees")
{
    workingDirOption,
};
cleanupCommand.SetAction(parseResult => CleanupCommand.ExecuteAsync(parseResult.GetValue(workingDirOption)!));
rootCommand.Subcommands.Add(cleanupCommand);

// -----------------------------------------------------------------------------

return await rootCommand.Parse(args).InvokeAsync();
