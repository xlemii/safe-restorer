namespace SafeRestorer.Core;

/// <summary>
/// Recognises files that are never worth backing up: dependency and cache folders that can be recreated,
/// Windows/macOS thumbnail caches, Office lock files, temp files and unfinished downloads.
/// Kept conservative on purpose: anything that could hold user data (e.g. .git, bin, build) is kept.
/// </summary>
public static class JunkFilter
{
    private static readonly HashSet<string> JunkFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "__pycache__", ".pytest_cache", ".mypy_cache", ".sass-cache",
        "$RECYCLE.BIN", "System Volume Information",
    };

    private static readonly HashSet<string> JunkFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Thumbs.db", "ehthumbs.db", "ehthumbs_vista.db", "desktop.ini", ".DS_Store",
    };

    private static readonly HashSet<string> JunkExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".crdownload", FileCopier.PartialSuffix,
    };

    /// <summary>True when the file (path relative to the backed-up folder) is junk.</summary>
    public static bool IsJunk(string relativePath)
    {
        var parts = relativePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        for (var i = 0; i < parts.Length - 1; i++)
            if (JunkFolders.Contains(parts[i])) return true;

        var name = parts[^1];
        return JunkFiles.Contains(name)
               || name.StartsWith("~$", StringComparison.Ordinal)   // Office lock files
               || JunkExtensions.Contains(Path.GetExtension(name));
    }

    /// <summary>Copy of the scan without junk files; <see cref="ScanResult.JunkCount"/> tells how many were dropped.</summary>
    public static ScanResult WithoutJunk(ScanResult scan)
    {
        var filtered = new ScanResult { Root = scan.Root, ExcludedCount = scan.ExcludedCount };
        filtered.Directories.AddRange(scan.Directories.Where(d => !IsJunk(Path.Combine(d, "x"))));
        filtered.Skipped.AddRange(scan.Skipped);
        foreach (var file in scan.Files)
        {
            if (IsJunk(file.RelativePath))
            {
                filtered.JunkCount++;
                filtered.JunkBytes += file.Length;
            }
            else
            {
                filtered.Files.Add(file);
            }
        }
        return filtered;
    }
}
