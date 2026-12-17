using System.Text.Json;
using Cheese.Workspace;
using NUnit.Framework;

namespace Cheese.UnitTests.Workspace;

/// <summary>
/// M0 workspace command tests. They only use tiny commands such as `dotnet --version`
/// and temporary directories; no build or restore is started.
/// </summary>
[TestFixture]
public class WorkspaceCommandsTest
{
    private readonly List<string> _roots = [];

    [TearDown]
    public void TearDown()
    {
        foreach (var root in _roots)
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
            catch
            {
                // Best-effort cleanup of test scratch directories only.
            }
        }

        _roots.Clear();
    }

    private string CreateWorkspace(WorkspaceConfig? config = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "cheese-m0-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".cheese"));
        _roots.Add(root);

        if (config is not null)
            File.WriteAllText(WorkspaceConfigFile.GetPath(root), JsonSerializer.Serialize(config));

        return root;
    }

    private static StepDefinition DotnetVersionStep() =>
        new() { Name = "dotnet version", Run = ["dotnet", "--version"] };

    [Test]
    public void Init_CreatesMissingConfig_AndKeepsExistingContent()
    {
        var root = CreateWorkspace();
        var path = WorkspaceConfigFile.GetPath(root);

        Assert.That(WorkspaceCommands.Init(root, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
        Assert.That(File.Exists(path), Is.True);
        Assert.That(WorkspaceConfigFile.TryLoad(root, out _, out var error), Is.True, error);

        File.WriteAllText(path, "{\"schemaVersion\":1,\"tools\":[]}");
        Assert.That(WorkspaceCommands.Init(root, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
        Assert.That(File.ReadAllText(path), Is.EqualTo("{\"schemaVersion\":1,\"tools\":[]}"));
    }

    [Test]
    public void Init_DryRun_DoesNotCreateAnything()
    {
        var root = CreateWorkspace();

        Assert.That(WorkspaceCommands.Init(root, true), Is.EqualTo(WorkspaceCommands.ExitSuccess));
        Assert.That(File.Exists(WorkspaceConfigFile.GetPath(root)), Is.False);
    }

    [Test]
    public void Clean_RemovesOnlyRegisteredBuildOutput()
    {
        var config = new WorkspaceConfig { Clean = ["artifacts"] };
        var root = CreateWorkspace(config);
        Directory.CreateDirectory(Path.Combine(root, "artifacts"));
        File.WriteAllText(Path.Combine(root, "artifacts", "a.dll"), "x");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        File.WriteAllText(Path.Combine(root, "src", "keep.cs"), "x");

        Assert.That(WorkspaceCommands.Clean(root, config, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
        Assert.That(Directory.Exists(Path.Combine(root, "artifacts")), Is.False);
        Assert.That(File.Exists(Path.Combine(root, "src", "keep.cs")), Is.True);
    }

    [TestCase(".")]
    [TestCase("../escape")]
    [TestCase(".git")]
    [TestCase(".cheese")]
    public void Clean_RejectsUnsafeTargets(string relative)
    {
        var config = new WorkspaceConfig { Clean = [relative] };
        var root = CreateWorkspace(config);
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "x");
        File.WriteAllText(Path.Combine(root, ".cheese", "workspace.json"), "{}");

        Assert.That(WorkspaceCommands.Clean(root, config, false), Is.EqualTo(WorkspaceCommands.ExitConfigError));
        Assert.That(Directory.Exists(Path.Combine(root, ".git")), Is.True);
        Assert.That(File.Exists(Path.Combine(root, ".cheese", "workspace.json")), Is.True);
    }

    [Test]
    public void Clean_DryRun_KeepsBuildOutput()
    {
        var config = new WorkspaceConfig { Clean = ["artifacts"] };
        var root = CreateWorkspace(config);
        Directory.CreateDirectory(Path.Combine(root, "artifacts"));
        File.WriteAllText(Path.Combine(root, "artifacts", "a.dll"), "x");

        Assert.That(WorkspaceCommands.Clean(root, config, true), Is.EqualTo(WorkspaceCommands.ExitSuccess));
        Assert.That(File.Exists(Path.Combine(root, "artifacts", "a.dll")), Is.True);
    }

    [Test]
    public void Build_MissingArtifact_ReturnsArtifactMissing()
    {
        var config = new WorkspaceConfig
        {
            Build = [DotnetVersionStep()],
            Artifacts = ["not-produced.bin"],
        };
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Build(root, config, false), Is.EqualTo(WorkspaceCommands.ExitArtifactMissing));
    }

    [Test]
    public void Build_ArtifactWildcard_AcceptsExistingFile()
    {
        var config = new WorkspaceConfig
        {
            Build = [DotnetVersionStep()],
            Artifacts = ["out/kitx*"],
        };
        var root = CreateWorkspace(config);
        Directory.CreateDirectory(Path.Combine(root, "out"));
        File.WriteAllText(Path.Combine(root, "out", "kitx.exe"), "x");

        Assert.That(WorkspaceCommands.Build(root, config, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
    }

    [Test]
    public void Build_WithoutSteps_IsConfigError()
    {
        var config = new WorkspaceConfig();
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Build(root, config, false), Is.EqualTo(WorkspaceCommands.ExitConfigError));
    }

    [Test]
    public void Test_DeclaredStepsReturnSuccess()
    {
        var config = new WorkspaceConfig { Test = [DotnetVersionStep()] };
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Test(root, config, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
    }

    [Test]
    public void Bootstrap_PresentTool_ReturnsSuccess()
    {
        var config = new WorkspaceConfig
        {
            Tools =
            [
                new ToolRequirement
                {
                    Name = "dotnet",
                    Probe = ["dotnet", "--version"],
                    Expect = @"^\d+\.",
                },
            ],
        };
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Bootstrap(root, config, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
    }

    [Test]
    public void Bootstrap_MissingToolWithoutInstall_ReturnsToolchainError()
    {
        var config = new WorkspaceConfig
        {
            Tools =
            [
                new ToolRequirement
                {
                    Name = "missing",
                    Probe = ["cheese-m0-missing-tool-xyz"],
                    Hint = "install it",
                },
            ],
        };
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Bootstrap(root, config, false), Is.EqualTo(WorkspaceCommands.ExitToolchainError));
    }

    [Test]
    public void Restore_MissingDeclaredLockfile_ReturnsLockfileProblem()
    {
        var config = new WorkspaceConfig
        {
            Restore = [DotnetVersionStep()],
            Lockfiles = ["Cargo.lock"],
        };
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Restore(root, config, false), Is.EqualTo(WorkspaceCommands.ExitLockfileProblem));
    }

    [Test]
    public void Restore_UnchangedLockfile_ReturnsSuccess()
    {
        var config = new WorkspaceConfig
        {
            Restore = [DotnetVersionStep()],
            Lockfiles = ["Cargo.lock"],
        };
        var root = CreateWorkspace(config);
        File.WriteAllText(Path.Combine(root, "Cargo.lock"), "version = 3\n");

        Assert.That(WorkspaceCommands.Restore(root, config, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
    }

    [Test]
    public void TryLoad_RejectsUnsupportedSchemaVersion()
    {
        var root = CreateWorkspace(new WorkspaceConfig { SchemaVersion = 99 });

        Assert.That(WorkspaceConfigFile.TryLoad(root, out _, out var error), Is.False);
        Assert.That(error, Does.Contain("schemaVersion"));
    }

    [Test]
    public void TryResolve_RejectsEscapingAndAbsolutePaths()
    {
        var root = Path.GetTempPath();

        Assert.That(WorkspacePaths.TryResolve(root, "../x", false, out _, out _), Is.False);
        Assert.That(WorkspacePaths.TryResolve(root, Path.Combine(root, "x"), false, out _, out _), Is.False);
        Assert.That(WorkspacePaths.TryResolve(root, "sub/x", false, out _, out _), Is.True);
        Assert.That(WorkspacePaths.TryResolve(root, ".", true, out _, out _), Is.True);
        Assert.That(WorkspacePaths.TryResolve(root, ".", false, out _, out _), Is.False);
    }

    [Test]
    public void Clean_WithoutRegisteredPaths_IsNoOp()
    {
        var config = new WorkspaceConfig();
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Clean(root, config, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
    }

    [Test]
    public void Check_MissingTool_ReturnsToolchainError()
    {
        var config = new WorkspaceConfig
        {
            Tools =
            [
                new ToolRequirement
                {
                    Name = "missing",
                    Probe = ["cheese-m0-missing-tool-xyz"],
                },
            ],
        };
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Check(root, config, false), Is.EqualTo(WorkspaceCommands.ExitToolchainError));
    }

    [Test]
    public void Check_ToolAndLockfile_ReturnsSuccess()
    {
        var config = new WorkspaceConfig
        {
            Tools =
            [
                new ToolRequirement
                {
                    Name = "dotnet",
                    Probe = ["dotnet", "--version"],
                },
            ],
            Lockfiles = ["Cargo.lock"],
        };
        var root = CreateWorkspace(config);
        File.WriteAllText(Path.Combine(root, "Cargo.lock"), "version = 3\n");

        Assert.That(WorkspaceCommands.Check(root, config, false), Is.EqualTo(WorkspaceCommands.ExitSuccess));
    }

    [Test]
    public void Check_EmptyConfig_IsConfigError()
    {
        var config = new WorkspaceConfig();
        var root = CreateWorkspace(config);

        Assert.That(WorkspaceCommands.Check(root, config, false), Is.EqualTo(WorkspaceCommands.ExitConfigError));
    }

    [Test]
    public void TryLoad_RejectsNullToolEntry()
    {
        var root = CreateWorkspace();
        File.WriteAllText(WorkspaceConfigFile.GetPath(root), "{\"schemaVersion\":1,\"tools\":[null]}");

        Assert.That(WorkspaceConfigFile.TryLoad(root, out _, out var error), Is.False);
        Assert.That(error, Does.Contain("tools[0]"));
    }

    [Test]
    public void TryLoad_RejectsNullStepEntry()
    {
        var root = CreateWorkspace();
        File.WriteAllText(WorkspaceConfigFile.GetPath(root), "{\"schemaVersion\":1,\"build\":[null]}");

        Assert.That(WorkspaceConfigFile.TryLoad(root, out _, out var error), Is.False);
        Assert.That(error, Does.Contain("build[0]"));
    }
}
