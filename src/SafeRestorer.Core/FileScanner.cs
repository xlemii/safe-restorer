using System.Security;

namespace SafeRestorer.Core;

public sealed record ScannedFile(string FullPath, string RelativePath, long Length);

public sealed class ScanResult
{
    public string Root { get; init; } = "";
    public List<ScannedFile> Files { get; } = [];
    /// <summary>Every directory (relative), so empty folders are recreated too.</summary>
    public List<string> Directories { get; } = [];
    public List<SkippedEntry> Skipped { get; } = [];

    /// <summary>Files left out on purpose by the user (not errors).</summary>
    public int ExcludedCount { get; set; }

    /// <summary>Relative paths of the files the user unticked.</summary>
    public List<string> ExcludedPaths { get; } = [];

    /// <summary>Junk files left out (see <see cref="JunkFilter"/>).</summary>
    public int JunkCount { get; set; }
    public long JunkBytes { get; set; }
    public long TotalBytes => Files.Sum(f => f.Length);
}

/// <summary>Lists every file under a folder. Skips links/junctions (they can loop) and unreadable folders.</summary>
public static class FileScanner
{
    public const string ReasonLink = "link";
    public const string ReasonAccess = "access";

    public static ScanResult Scan(string root, CancellationToken ct = default)
    {
        var result = new ScanResult { Root = root };
        var stack = new Stack<string>();
        stack.Push(root);
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = false,
            RecurseSubdirectories = false,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
        };

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options).ToList();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
            {
                result.Skipped.Add(new(Relative(root, dir), ReasonAccess + ": " + ex.Message));
                continue;
            }

            foreach (var entry in entries)
            {
                var relative = Relative(root, entry.FullName);
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    result.Skipped.Add(new(relative, ReasonLink));
                    continue;
                }

                if (entry is DirectoryInfo)
                {
                    result.Directories.Add(relative);
                    stack.Push(entry.FullName);
                }
                else if (entry is FileInfo file)
                {
                    result.Files.Add(new(file.FullName, relative, file.Length));
                }
            }
        }

        return result;
    }

    private static string Relative(string root, string path)
    {
        var rel = Path.GetRelativePath(root, path);
        return rel == "." ? "" : rel;
    }
}
