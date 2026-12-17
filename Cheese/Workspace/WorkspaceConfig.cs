using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cheese.Workspace;

/// <summary>
/// Shape of <c>.cheese/workspace.json</c>. Only the M0 commands read this file;
/// legacy Cheese verbs (setup / scripts / reference) are unaffected.
/// </summary>
public sealed class WorkspaceConfig
{
    public int SchemaVersion { get; set; } = 1;

    public List<ToolRequirement> Tools { get; set; } = [];

    public List<StepDefinition> Restore { get; set; } = [];

    public List<StepDefinition> Check { get; set; } = [];

    public List<StepDefinition> Build { get; set; } = [];

    public List<StepDefinition> Test { get; set; } = [];

    /// <summary>Lock files whose content must not change while restore runs.</summary>
    public List<string> Lockfiles { get; set; } = [];

    /// <summary>Files (or single-level file wildcards such as <c>target/debug/kitx*</c>) expected after build.</summary>
    public List<string> Artifacts { get; set; } = [];

    /// <summary>Workspace-relative build output paths that <c>cheese clean</c> may delete.</summary>
    public List<string> Clean { get; set; } = [];
}

/// <summary>A single command executed by restore / check / build / test.</summary>
public sealed class StepDefinition
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Program followed by its arguments. No shell is involved.</summary>
    public List<string> Run { get; set; } = [];

    /// <summary>Workspace-relative working directory; defaults to the workspace root.</summary>
    public string? Cwd { get; set; }
}

/// <summary>A toolchain probe used by bootstrap and check.</summary>
public sealed class ToolRequirement
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Program followed by its arguments, e.g. ["rustc", "--version"].</summary>
    public List<string> Probe { get; set; } = [];

    /// <summary>Optional regular expression the probe output must match.</summary>
    public string? Expect { get; set; }

    /// <summary>Optional command that installs the toolchain when the probe fails.</summary>
    public List<string>? Install { get; set; }

    /// <summary>Human-readable remediation shown when the tool is missing and cannot be installed automatically.</summary>
    public string? Hint { get; set; }
}

public static class WorkspaceConfigFile
{
    public const string RelativePath = ".cheese/workspace.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string GetPath(string root) =>
        Path.Combine(root, ".cheese", "workspace.json");

    public static bool TryLoad(string root, out WorkspaceConfig config, out string error)
    {
        config = new WorkspaceConfig();
        error = string.Empty;

        var path = GetPath(root);
        if (!File.Exists(path))
        {
            error = $"workspace config not found: {RelativePath}. Run `cheese init` first.";
            return false;
        }

        try
        {
            var json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<WorkspaceConfig>(json, SerializerOptions);
            if (parsed is null)
            {
                error = $"{RelativePath} is empty.";
                return false;
            }

            parsed.Tools ??= [];
            parsed.Restore ??= [];
            parsed.Check ??= [];
            parsed.Build ??= [];
            parsed.Test ??= [];
            parsed.Lockfiles ??= [];
            parsed.Artifacts ??= [];
            parsed.Clean ??= [];

            var nullErrors = new List<string>();

            for (var i = 0; i < parsed.Tools.Count; i++)
            {
                if (parsed.Tools[i] is null)
                {
                    nullErrors.Add($"tools[{i}] is null; remove it or provide an object.");
                    continue;
                }

                parsed.Tools[i].Probe ??= [];
            }

            NormalizeSteps("restore", parsed.Restore, nullErrors);
            NormalizeSteps("check", parsed.Check, nullErrors);
            NormalizeSteps("build", parsed.Build, nullErrors);
            NormalizeSteps("test", parsed.Test, nullErrors);
            RejectNullStrings("lockfiles", parsed.Lockfiles, nullErrors);
            RejectNullStrings("artifacts", parsed.Artifacts, nullErrors);
            RejectNullStrings("clean", parsed.Clean, nullErrors);

            if (nullErrors.Count > 0)
            {
                error = string.Join(Environment.NewLine, nullErrors);
                return false;
            }

            var errors = Validate(parsed);
            if (errors.Count > 0)
            {
                error = string.Join(Environment.NewLine, errors);
                return false;
            }

            config = parsed;
            return true;
        }
        catch (JsonException ex)
        {
            error = $"{RelativePath} is not valid JSON: {ex.Message}";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"cannot read {RelativePath}: {ex.Message}";
            return false;
        }
    }

    private static void NormalizeSteps(string phase, List<StepDefinition> steps, List<string> errors)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i] is null)
            {
                errors.Add($"{phase}[{i}] is null; remove it or provide an object.");
                continue;
            }

            steps[i].Run ??= [];
        }
    }

    private static void RejectNullStrings(string key, List<string> values, List<string> errors)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is null)
                errors.Add($"{key}[{i}] is null; remove it.");
        }
    }

    private static List<string> Validate(WorkspaceConfig config)
    {
        var errors = new List<string>();

        if (config.SchemaVersion != 1)
            errors.Add($"unsupported schemaVersion {config.SchemaVersion}; this Cheese build understands schemaVersion 1.");

        ValidateSteps("restore", config.Restore, errors);
        ValidateSteps("check", config.Check, errors);
        ValidateSteps("build", config.Build, errors);
        ValidateSteps("test", config.Test, errors);

        for (var i = 0; i < config.Tools.Count; i++)
        {
            var tool = config.Tools[i];
            var label = string.IsNullOrWhiteSpace(tool.Name) ? $"tools[{i}]" : $"tools[{i}] '{tool.Name}'";

            if (string.IsNullOrWhiteSpace(tool.Name))
                errors.Add($"{label}: name is required.");

            if (tool.Probe.Count == 0 || tool.Probe.Any(string.IsNullOrEmpty))
                errors.Add($"{label}: probe must contain at least a program name and no null/empty arguments.");

            if (!string.IsNullOrWhiteSpace(tool.Expect))
            {
                try
                {
                    _ = new Regex(tool.Expect);
                }
                catch (ArgumentException ex)
                {
                    errors.Add($"{label}: invalid expect regular expression: {ex.Message}");
                }
            }

            if (tool.Install is not null && (tool.Install.Count == 0 || tool.Install.Any(string.IsNullOrEmpty)))
                errors.Add($"{label}: install, when present, must contain at least a program name and no null/empty arguments.");
        }

        return errors;
    }

    private static void ValidateSteps(string phase, List<StepDefinition> steps, List<string> errors)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var label = string.IsNullOrWhiteSpace(step.Name) ? $"{phase}[{i}]" : $"{phase}[{i}] '{step.Name}'";

            if (step.Run.Count == 0 || step.Run.Any(string.IsNullOrEmpty))
                errors.Add($"{label}: run must contain at least a program name and no null/empty arguments.");
        }
    }
}
