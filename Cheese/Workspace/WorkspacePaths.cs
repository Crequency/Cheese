namespace Cheese.Workspace;

public static class WorkspacePaths
{
    public static string NormalizeRoot(string root)
    {
        var full = Path.GetFullPath(root);
        var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // Keep the filesystem root ("C:\" / "/") intact instead of turning it into "C:".
        if (trimmed.Length == 0) return full;
        if (OperatingSystem.IsWindows() && trimmed.EndsWith(':')) return full;
        return trimmed;
    }

    /// <summary>
    /// Resolves a workspace-relative path and rejects absolute paths and paths escaping the root.
    /// </summary>
    public static bool TryResolve(string root, string relativePath, bool allowRoot, out string fullPath, out string error)
    {
        fullPath = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(relativePath))
        {
            error = "path is empty.";
            return false;
        }

        if (Path.IsPathRooted(relativePath))
        {
            error = $"absolute path is not allowed: '{relativePath}'.";
            return false;
        }

        var rootFull = NormalizeRoot(root);
        string candidate;
        try
        {
            candidate = Path.GetFullPath(Path.Combine(rootFull, relativePath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = $"invalid path '{relativePath}': {ex.Message}";
            return false;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var trimmedCandidate = candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootComparable = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(trimmedCandidate, rootComparable, comparison))
        {
            if (allowRoot)
            {
                fullPath = candidate;
                return true;
            }

            error = $"path must not be the workspace root: '{relativePath}'.";
            return false;
        }

        var prefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, comparison))
        {
            error = $"path escapes the workspace root: '{relativePath}'.";
            return false;
        }

        fullPath = candidate;
        return true;
    }

    public static string RelativeForDisplay(string root, string fullPath)
    {
        var relative = Path.GetRelativePath(NormalizeRoot(root), fullPath);
        return string.IsNullOrEmpty(relative) ? "." : relative;
    }
}

public static class WorkspaceLocator
{
    /// <summary>Walks upward from <paramref name="startDirectory"/> looking for a .cheese directory.</summary>
    public static string? FindRoot(string startDirectory)
    {
        var current = new DirectoryInfo(Path.GetFullPath(startDirectory));

        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, ".cheese")))
                return current.FullName;
            current = current.Parent;
        }

        return null;
    }
}
