using CommandLine;
using Cheese.Workspace;

namespace Cheese.Options;

[Verb("init", HelpText = "Create a missing .cheese/workspace.json; existing files are never overwritten.")]
public class InitOptions : Options
{
}

[Verb("bootstrap", HelpText = "Check required toolchains and run declared install steps for missing ones.")]
public class BootstrapOptions : Options
{
}

[Verb("restore", HelpText = "Restore locked dependencies and report lockfile drift.")]
public class RestoreOptions : Options
{
}

[Verb("build", HelpText = "Run the configured build steps and verify declared artifacts.")]
public class BuildOptions : Options
{
}

[Verb("test", HelpText = "Run the configured test steps; the first failing step makes the command exit non-zero.")]
public class TestOptions : Options
{
}

[Verb("clean", HelpText = "Remove only the build outputs registered in .cheese/workspace.json.")]
public class CleanOptions : Options
{
}

[Verb("check", HelpText = "Run configured tool, lockfile and static checks for local and CI use.")]
public class CheckOptions : Options
{
}

public static class WorkspaceOptionsExtensions
{
    public static int Execute(this InitOptions options) => WorkspaceCommands.Init(options.DryRun);

    public static int Execute(this BootstrapOptions options) => WorkspaceCommands.Bootstrap(options.DryRun);

    public static int Execute(this RestoreOptions options) => WorkspaceCommands.Restore(options.DryRun);

    public static int Execute(this BuildOptions options) => WorkspaceCommands.Build(options.DryRun);

    public static int Execute(this TestOptions options) => WorkspaceCommands.Test(options.DryRun);

    public static int Execute(this CleanOptions options) => WorkspaceCommands.Clean(options.DryRun);

    public static int Execute(this CheckOptions options) => WorkspaceCommands.Check(options.DryRun);
}
