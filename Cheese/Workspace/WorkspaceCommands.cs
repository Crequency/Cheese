using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Cheese.Workspace;

/// <summary>
/// M0 workspace commands: init / bootstrap / restore / check / build / test / clean.
/// Every command runs against the nearest ancestor directory that contains .cheese.
/// </summary>
public static class WorkspaceCommands
{
    public const int ExitSuccess = 0;
    public const int ExitConfigError = 2;
    public const int ExitToolchainError = 3;
    public const int ExitStepFailed = 4;
    public const int ExitLockfileProblem = 5;
    public const int ExitArtifactMissing = 6;

    /// <summary>Written by `cheese init` only when .cheese/workspace.json does not exist yet.</summary>
    public const string DefaultWorkspaceConfig =
"""
{
  "schemaVersion": 1,
  "tools": [],
  "restore": [],
  "check": [],
  "build": [],
  "test": [],
  "lockfiles": [],
  "artifacts": [],
  "clean": []
}
""";

    // ---------------------------------------------------------------- init

    public static int Init(bool dryRun) => Init(Environment.CurrentDirectory, dryRun);

    public static int Init(string startDirectory, bool dryRun)
    {
        var root = WorkspaceLocator.FindRoot(startDirectory) ?? WorkspacePaths.NormalizeRoot(startDirectory);
        var cheeseDir = Path.Combine(root, ".cheese");

        if (File.Exists(cheeseDir))
        {
            Error($"'{cheeseDir}' exists as a file; cannot create the .cheese directory.");
            return ExitConfigError;
        }

        var configPath = WorkspaceConfigFile.GetPath(root);
        var exists = File.Exists(configPath);

        if (dryRun)
        {
            Console.WriteLine(exists
                ? $"[dry-run] {WorkspaceConfigFile.RelativePath} already exists; would leave it untouched"
                : $"[dry-run] would create {WorkspaceConfigFile.RelativePath}");
            return ExitSuccess;
        }

        try
        {
            Directory.CreateDirectory(cheeseDir);

            if (exists)
            {
                Info($"{WorkspaceConfigFile.RelativePath} already exists; left untouched");
            }
            else
            {
                File.WriteAllText(configPath, DefaultWorkspaceConfig + Environment.NewLine);
                Info($"created {WorkspaceConfigFile.RelativePath}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error($"cannot initialise the workspace: {ex.Message}");
            return ExitConfigError;
        }

        return ExitSuccess;
    }

    // ----------------------------------------------------------- bootstrap

    public static int Bootstrap(bool dryRun)
    {
        if (!TryGetRoot(out var root)) return ExitConfigError;
        var config = Load(root);
        return config is null ? ExitConfigError : Bootstrap(root, config, dryRun);
    }

    public static int Bootstrap(string root, WorkspaceConfig config, bool dryRun)
    {
        if (config.Tools.Count == 0)
        {
            Error("no tools declared in .cheese/workspace.json; nothing to bootstrap.");
            return ExitConfigError;
        }

        var failed = false;

        foreach (var tool in config.Tools)
        {
            if (Probe(root, tool, out var observed, out var detail))
            {
                Info($"[ok] {tool.Name}: {FirstLine(observed)}");
                continue;
            }

            Error($"[missing] {tool.Name}: {detail}");
            if (!string.IsNullOrWhiteSpace(tool.Hint))
                Error($"  fix: {tool.Hint}");

            if (tool.Install is not { Count: > 0 })
            {
                failed = true;
                continue;
            }

            if (dryRun)
            {
                Console.WriteLine($"[dry-run] would run install for {tool.Name}: {ProcessRunner.Describe(tool.Install)}");
                failed = true;
                continue;
            }

            Info($"[bootstrap] {tool.Name}: {ProcessRunner.Describe(tool.Install)}");
            var install = ProcessRunner.Run(tool.Install, root, echo: true);
            if (!install.Started || install.ExitCode != 0)
            {
                Error($"[bootstrap] install for {tool.Name} failed: {FirstLine(install.StandardError)}");
                failed = true;
                continue;
            }

            if (Probe(root, tool, out observed, out detail))
                Info($"[ok] {tool.Name}: {FirstLine(observed)}");
            else
            {
                Error($"[missing] {tool.Name} is still unavailable after install: {detail}");
                failed = true;
            }
        }

        return failed ? ExitToolchainError : ExitSuccess;
    }

    // ------------------------------------------------------------- restore

    public static int Restore(bool dryRun)
    {
        if (!TryGetRoot(out var root)) return ExitConfigError;
        var config = Load(root);
        return config is null ? ExitConfigError : Restore(root, config, dryRun);
    }

    public static int Restore(string root, WorkspaceConfig config, bool dryRun)
    {
        if (config.Restore.Count == 0)
        {
            Error("no restore steps configured in .cheese/workspace.json.");
            return ExitConfigError;
        }

        // Snapshot declared lock files first; a missing lock file is a hard error for a locked restore.
        var before = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var relative in config.Lockfiles)
        {
            if (!WorkspacePaths.TryResolve(root, relative, allowRoot: false, out var full, out var pathError))
            {
                Error($"lockfiles: {pathError}");
                return ExitConfigError;
            }

            if (!File.Exists(full))
            {
                Error($"declared lockfile is missing: {relative}");
                return ExitLockfileProblem;
            }

            if (!TryHashFile(full, out var hash, out var hashError))
            {
                Error($"cannot read lockfile {relative}: {hashError}");
                return ExitConfigError;
            }

            before[relative] = hash;
        }

        var code = RunSteps(root, config.Restore, dryRun, "restore");
        if (code != ExitSuccess) return code;

        var drift = false;
        foreach (var pair in before)
        {
            if (!WorkspacePaths.TryResolve(root, pair.Key, allowRoot: false, out var full, out _))
            {
                drift = true;
                continue;
            }

            if (!File.Exists(full))
            {
                Error($"lockfile disappeared during restore: {pair.Key}");
                drift = true;
                continue;
            }

            if (!TryHashFile(full, out var after, out var afterError))
            {
                Error($"cannot read lockfile {pair.Key}: {afterError}");
                return ExitConfigError;
            }

            if (!string.Equals(pair.Value, after, StringComparison.OrdinalIgnoreCase))
            {
                Error($"lockfile drift detected: {pair.Key} (before {ShortHash(pair.Value)}, after {ShortHash(after)})");
                drift = true;
            }
        }

        if (drift)
        {
            Info("the lockfile changed or disappeared during restore; review the dependency change before committing.");
            ShowGitDiff(root, config.Lockfiles);
            return ExitLockfileProblem;
        }

        Info($"restore ok ({before.Count} lockfile(s) unchanged).");
        return ExitSuccess;
    }

    // --------------------------------------------------------------- build

    public static int Build(bool dryRun)
    {
        if (!TryGetRoot(out var root)) return ExitConfigError;
        var config = Load(root);
        return config is null ? ExitConfigError : Build(root, config, dryRun);
    }

    public static int Build(string root, WorkspaceConfig config, bool dryRun)
    {
        if (config.Build.Count == 0)
        {
            Error("no build steps configured in .cheese/workspace.json.");
            return ExitConfigError;
        }

        var code = RunSteps(root, config.Build, dryRun, "build");
        if (code != ExitSuccess) return code;

        if (dryRun) return ExitSuccess;

        if (config.Artifacts.Count == 0)
        {
            Info("build steps succeeded; no artifacts declared.");
            return ExitSuccess;
        }

        var missing = new List<string>();
        foreach (var relative in config.Artifacts)
        {
            if (!WorkspacePaths.TryResolve(root, relative, allowRoot: false, out var full, out var pathError))
            {
                Error($"artifacts: {pathError}");
                return ExitConfigError;
            }

            if (TryMatchArtifact(full, out var matches))
            {
                foreach (var match in matches)
                    Info($"[artifact] {relative} -> {match}");
            }
            else
            {
                Error($"[artifact missing] {relative}");
                missing.Add(relative);
            }
        }

        if (missing.Count > 0)
        {
            Error($"{missing.Count} declared artifact(s) were not produced.");
            return ExitArtifactMissing;
        }

        return ExitSuccess;
    }

    // ---------------------------------------------------------------- test

    public static int Test(bool dryRun)
    {
        if (!TryGetRoot(out var root)) return ExitConfigError;
        var config = Load(root);
        return config is null ? ExitConfigError : Test(root, config, dryRun);
    }

    public static int Test(string root, WorkspaceConfig config, bool dryRun)
    {
        if (config.Test.Count == 0)
        {
            Error("no test steps configured in .cheese/workspace.json.");
            return ExitConfigError;
        }

        return RunSteps(root, config.Test, dryRun, "test");
    }

    // --------------------------------------------------------------- clean

    public static int Clean(bool dryRun)
    {
        if (!TryGetRoot(out var root)) return ExitConfigError;
        var config = Load(root);
        return config is null ? ExitConfigError : Clean(root, config, dryRun);
    }

    public static int Clean(string root, WorkspaceConfig config, bool dryRun)
    {
        if (config.Clean.Count == 0)
        {
            Info("no clean paths registered; nothing removed.");
            return ExitSuccess;
        }

        var targets = new List<(string Relative, string Full)>();
        foreach (var relative in config.Clean)
        {
            if (!WorkspacePaths.TryResolve(root, relative, allowRoot: false, out var full, out var pathError))
            {
                Error($"clean: {pathError}");
                return ExitConfigError;
            }

            if (!IsSafeCleanTarget(root, full))
            {
                Error($"clean: refusing to remove protected path '{relative}'.");
                return ExitConfigError;
            }

            targets.Add((relative, full));
        }

        foreach (var (relative, full) in targets)
        {
            var exists = File.Exists(full) || Directory.Exists(full);

            if (dryRun)
            {
                Console.WriteLine(exists ? $"[dry-run] would remove {relative}" : $"[dry-run] absent {relative}");
                continue;
            }

            if (!exists)
            {
                Info($"absent, nothing to do: {relative}");
                continue;
            }

            try
            {
                if (File.Exists(full)) File.Delete(full);
                else Directory.Delete(full, recursive: true);
                Info($"removed {relative}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Error($"failed to remove {relative}: {ex.Message}");
                return ExitConfigError;
            }
        }

        return ExitSuccess;
    }

    // --------------------------------------------------------------- check

    public static int Check(bool dryRun)
    {
        if (!TryGetRoot(out var root)) return ExitConfigError;
        var config = Load(root);
        return config is null ? ExitConfigError : Check(root, config, dryRun);
    }

    public static int Check(string root, WorkspaceConfig config, bool dryRun)
    {
        if (config.Tools.Count == 0 && config.Check.Count == 0 && config.Lockfiles.Count == 0)
        {
            Error("nothing to check: configure tools, lockfiles or check steps in .cheese/workspace.json.");
            return ExitConfigError;
        }

        var code = ExitSuccess;

        foreach (var tool in config.Tools)
        {
            if (Probe(root, tool, out var observed, out var detail))
            {
                Info($"[ok] {tool.Name}: {FirstLine(observed)}");
            }
            else
            {
                Error($"[missing] {tool.Name}: {detail}");
                if (!string.IsNullOrWhiteSpace(tool.Hint))
                    Error($"  fix: {tool.Hint}");
                if (code == ExitSuccess) code = ExitToolchainError;
            }
        }

        foreach (var relative in config.Lockfiles)
        {
            if (!WorkspacePaths.TryResolve(root, relative, allowRoot: false, out var full, out var pathError))
            {
                Error($"lockfiles: {pathError}");
                if (code == ExitSuccess) code = ExitConfigError;
                continue;
            }

            if (File.Exists(full))
            {
                Info($"[ok] lockfile {relative}");
            }
            else
            {
                Error($"[missing] lockfile {relative}");
                if (code == ExitSuccess) code = ExitLockfileProblem;
            }
        }

        if (config.Check.Count > 0)
        {
            var stepsCode = RunSteps(root, config.Check, dryRun, "check");
            if (stepsCode != ExitSuccess && code == ExitSuccess) code = stepsCode;
        }

        return code;
    }

    // -------------------------------------------------------------- helpers

    private static bool TryGetRoot(out string root)
    {
        var found = WorkspaceLocator.FindRoot(Environment.CurrentDirectory);
        if (found is null)
        {
            Error("not in a Cheese workspace: no .cheese directory was found upward from the current directory. Run `cheese init` first.");
            root = string.Empty;
            return false;
        }

        root = found;
        return true;
    }

    private static WorkspaceConfig? Load(string root)
    {
        if (!WorkspaceConfigFile.TryLoad(root, out var config, out var error))
        {
            Error(error);
            return null;
        }

        return config;
    }

    private static int RunSteps(string root, IReadOnlyList<StepDefinition> steps, bool dryRun, string phase)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var label = string.IsNullOrWhiteSpace(step.Name) ? ProcessRunner.Describe(step.Run) : step.Name;

            string cwd;
            if (string.IsNullOrWhiteSpace(step.Cwd) || step.Cwd == ".")
            {
                cwd = WorkspacePaths.NormalizeRoot(root);
            }
            else if (!WorkspacePaths.TryResolve(root, step.Cwd, allowRoot: false, out cwd, out var cwdError))
            {
                Error($"{phase}: step '{label}': {cwdError}");
                return ExitConfigError;
            }

            Info($"[{phase} {i + 1}/{steps.Count}] {label}");
            Info($"  $ {ProcessRunner.Describe(step.Run)} (cwd: {WorkspacePaths.RelativeForDisplay(root, cwd)})");

            if (dryRun) continue;

            if (!Directory.Exists(cwd))
            {
                Error($"working directory does not exist: {cwd}");
                return ExitConfigError;
            }

            var result = ProcessRunner.Run(step.Run, cwd, echo: true);
            if (!result.Started)
            {
                var program = step.Run.Count > 0 ? step.Run[0] : "(empty command)";
                Error($"could not start '{program}': {FirstLine(result.StandardError)}");
                return ExitToolchainError;
            }

            if (result.ExitCode != 0)
            {
                Error($"step '{label}' ({ProcessRunner.Describe(step.Run)}) failed with exit code {result.ExitCode}.");
                return ExitStepFailed;
            }
        }

        return ExitSuccess;
    }

    private static bool Probe(string root, ToolRequirement tool, out string observed, out string detail)
    {
        observed = string.Empty;
        detail = string.Empty;

        if (tool.Probe.Count == 0)
        {
            detail = "probe is not configured.";
            return false;
        }

        var result = ProcessRunner.Run(tool.Probe, root, echo: false);
        if (!result.Started)
        {
            detail = FirstLine(result.StandardError);
            return false;
        }

        observed = result.StandardOutput.Trim();
        if (result.ExitCode != 0)
        {
            detail = $"probe exited with code {result.ExitCode}: {FirstLine(result.StandardError)}";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(tool.Expect))
        {
            try
            {
                if (!Regex.IsMatch(observed, tool.Expect, RegexOptions.Multiline | RegexOptions.CultureInvariant))
                {
                    detail = $"version check failed: output '{FirstLine(observed)}' does not match /{tool.Expect}/";
                    return false;
                }
            }
            catch (ArgumentException ex)
            {
                detail = $"invalid expect regular expression: {ex.Message}";
                return false;
            }
        }

        detail = "ok";
        return true;
    }

    private static bool TryMatchArtifact(string fullPath, out List<string> matches)
    {
        matches = new List<string>();
        var directory = Path.GetDirectoryName(fullPath);
        var name = Path.GetFileName(fullPath);

        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(name)) return false;

        if (name.IndexOfAny(new[] { '*', '?' }) < 0)
        {
            if (File.Exists(fullPath) || Directory.Exists(fullPath))
            {
                matches.Add(fullPath);
                return true;
            }

            return false;
        }

        if (!Directory.Exists(directory)) return false;

        try
        {
            foreach (var candidate in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                var candidateName = Path.GetFileName(candidate);
                if (FileSystemName.MatchesSimpleExpression(name, candidateName, ignoreCase: OperatingSystem.IsWindows()))
                    matches.Add(candidate);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        matches.Sort(StringComparer.Ordinal);
        return matches.Count > 0;
    }

    private static bool IsSafeCleanTarget(string root, string fullPath)
    {
        var rootFull = WorkspacePaths.NormalizeRoot(root);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        foreach (var protectedName in new[] { ".git", ".cheese" })
        {
            var protectedPath = Path.Combine(rootFull, protectedName);
            if (string.Equals(fullPath, protectedPath, comparison)) return false;
            if (fullPath.StartsWith(protectedPath + Path.DirectorySeparatorChar, comparison)) return false;
        }

        return true;
    }

    private static bool TryHashFile(string path, out string hash, out string error)
    {
        hash = string.Empty;
        error = string.Empty;

        try
        {
            hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string ShortHash(string hash) => hash[..Math.Min(12, hash.Length)];

    private static void ShowGitDiff(string root, IReadOnlyList<string> relativePaths)
    {
        var command = new List<string> { "git", "diff", "--no-color", "--" };
        command.AddRange(relativePaths);
        var diff = ProcessRunner.Run(command, root, echo: false);
        if (diff.Started && diff.ExitCode == 0 && !string.IsNullOrWhiteSpace(diff.StandardOutput))
            Console.Out.Write(diff.StandardOutput);
    }

    private static string FirstLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "(no output)";
        var line = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return line is null ? "(no output)" : line.Trim();
    }

    private static void Info(string message) => Console.WriteLine($"[cheese] {message}");

    private static void Error(string message) => Console.Error.WriteLine($"[cheese] error: {message}");
}
