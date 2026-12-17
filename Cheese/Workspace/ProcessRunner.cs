using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Cheese.Workspace;

public sealed class ProcessRunResult
{
    public bool Started { get; init; }

    public int ExitCode { get; init; }

    public string StandardOutput { get; init; } = string.Empty;

    public string StandardError { get; init; } = string.Empty;
}

public static class ProcessRunner
{
    /// <summary>
    /// Runs a program with ArgumentList (no shell), streams stdout/stderr and waits for exit.
    /// </summary>
    public static ProcessRunResult Run(IReadOnlyList<string> command, string workingDirectory, bool echo)
    {
        if (command.Count == 0)
            return new ProcessRunResult { Started = false, ExitCode = 2, StandardError = "command is empty." };

        var startInfo = new ProcessStartInfo
        {
            FileName = command[0],
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };

        for (var i = 1; i < command.Count; i++)
            startInfo.ArgumentList.Add(command[i]);

        var standardOutput = new StringBuilder();
        var standardError = new StringBuilder();

        try
        {
            using var process = new Process { StartInfo = startInfo };

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                lock (standardOutput) standardOutput.AppendLine(e.Data);
                if (echo) Console.Out.WriteLine(e.Data);
            };

            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                lock (standardError) standardError.AppendLine(e.Data);
                if (echo) Console.Error.WriteLine(e.Data);
            };

            if (!process.Start())
                return new ProcessRunResult
                {
                    Started = false,
                    ExitCode = 127,
                    StandardError = $"failed to start '{command[0]}'.",
                };

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();

            string stdoutText;
            string stderrText;
            lock (standardOutput) stdoutText = standardOutput.ToString();
            lock (standardError) stderrText = standardError.ToString();

            return new ProcessRunResult
            {
                Started = true,
                ExitCode = process.ExitCode,
                StandardOutput = stdoutText,
                StandardError = stderrText,
            };
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new ProcessRunResult
            {
                Started = false,
                ExitCode = 127,
                StandardError = $"failed to start '{command[0]}': {ex.Message}",
            };
        }
    }

    public static string Describe(IReadOnlyList<string> command) =>
        string.Join(" ", command.Select(QuoteIfNeeded));

    private static string QuoteIfNeeded(string argument)
    {
        if (argument.Length == 0 || argument.Any(c => char.IsWhiteSpace(c) || c == '"'))
            return "\"" + argument.Replace("\"", "\\\"") + "\"";
        return argument;
    }
}
