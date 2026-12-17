using System.Reflection;
using Cheese.Options;
using Cheese.Utils.EasterEggs;
using Cheese.Utils.General;
using CommandLine;

var assembly = Assembly.GetExecutingAssembly();

var version = assembly.GetName().Version;

var versionText = $"v{version?.Major}.{version?.Minor}.{version?.Build} ({version?.MinorRevision})";

if (args.Contains("nice"))
{
    _ = EasterEggsManager.Instance.Enter();

    return;
}

var result = Parser.Default.ParseArguments<
    Options, SetupOptions, ScriptsOptions, ReferenceOptions,
    InitOptions, BootstrapOptions, RestoreOptions, BuildOptions, TestOptions, CleanOptions, CheckOptions, object>(args);

result
    .WithParsed<Options>(options => options.Execute())
    // Parse command "setup"
    .WithParsed<SetupOptions>(options => options.Execute())
    // Parse command "scripts"
    .WithParsed<ScriptsOptions>(options => options.Execute())
    // Parse command "reference"
    .WithParsed<ReferenceOptions>(options => options.Execute())
    // M0 workspace commands: exit codes are part of the CLI contract (see Specification/M0/WorkspaceCommands.md)
    .WithParsed<InitOptions>(options => Environment.ExitCode = options.Execute())
    .WithParsed<BootstrapOptions>(options => Environment.ExitCode = options.Execute())
    .WithParsed<RestoreOptions>(options => Environment.ExitCode = options.Execute())
    .WithParsed<BuildOptions>(options => Environment.ExitCode = options.Execute())
    .WithParsed<TestOptions>(options => Environment.ExitCode = options.Execute())
    .WithParsed<CleanOptions>(options => Environment.ExitCode = options.Execute())
    .WithParsed<CheckOptions>(options => Environment.ExitCode = options.Execute())
    ;

// CommandLineParser prints help/version and returns NotParsed for those too.
// Only real parse errors become exit code 2 so that CI can tell them apart.
if (result is NotParsed<object> notParsed)
{
    var requestedHelpOrVersion = notParsed.Errors.Any(error =>
        error.Tag is ErrorType.HelpRequestedError
            or ErrorType.HelpVerbRequestedError
            or ErrorType.VersionRequestedError);

    if (!requestedHelpOrVersion)
        Environment.ExitCode = 2;
}

// In debug mode, read the console output before closing the app
DebugHelper.Instance.RequestAnyKey(onlyInDebugMode: true);
