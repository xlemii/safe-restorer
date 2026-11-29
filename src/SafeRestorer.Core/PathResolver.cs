namespace SafeRestorer.Core;

public enum TargetStatus
{
    /// <summary>Mapped through a Windows known folder (e.g. the new Desktop).</summary>
    KnownFolder,
    /// <summary>The original path is usable as is (its drive exists).</summary>
    SamePath,
    /// <summary>A similar location was found on another drive; the user should confirm it.</summary>
    Similar,
    /// <summary>Nothing fits; the user has to pick a folder.</summary>
    NeedsChoice,
    /// <summary>Chosen by the user.</summary>
    Manual,
}

public sealed record ResolvedTarget(TargetStatus Status, string? TargetPath);

/// <summary>Abstraction over the drives and folders of the current system (lets tests fake a fresh install).</summary>
public interface IFileSystemProbe
{
    bool DirectoryExists(string path);

    /// <summary>Roots of local fixed drives that are ready, e.g. <c>C:\</c>, <c>D:\</c>.</summary>
    IReadOnlyList<string> GetFixedDriveRoots();
}

public sealed class RealFileSystemProbe : IFileSystemProbe
{
    public bool DirectoryExists(string path) => Directory.Exists(path);

    public IReadOnlyList<string> GetFixedDriveRoots() =>
        DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => d.RootDirectory.FullName)
            .ToList();
}

/// <summary>Decides where a backed-up folder should be restored on the current system.</summary>
public sealed class PathResolver(IKnownFolderProvider knownFolders, IFileSystemProbe fileSystem, string? excludedRoot = null)
{
    public ResolvedTarget Resolve(BackupItem item)
    {
        // 1) Known folder: C:\Users\Old\Desktop\X -> <current Desktop>\X
        if (item.KnownFolder is { } kf && knownFolders.GetPath(kf) is { } basePath)
        {
            var target = string.IsNullOrEmpty(item.RelativePath) ? basePath : Path.Combine(basePath, item.RelativePath);
            return new(TargetStatus.KnownFolder, target);
        }

        var original = item.OriginalPath;
        var root = Path.GetPathRoot(original);
        if (string.IsNullOrEmpty(root)) return new(TargetStatus.NeedsChoice, null);

        var allRoots = fileSystem.GetFixedDriveRoots();
        var fixedRoots = allRoots
            .Where(r => excludedRoot is null || !PathUtil.IsSame(r, excludedRoot))
            .ToList();

        // 2) Same path, when its drive is still there. The drive that holds the backup is only used when the
        //    folder (or its parent) is still there, i.e. it is clearly the same disk (e.g. backup in D:\Backups,
        //    folder D:\Games). Otherwise it is probably the USB disk that now has the old letter.
        var onBackupDrive = excludedRoot is not null && PathUtil.IsSame(root, excludedRoot);
        var rootPresent = allRoots.Any(r => PathUtil.IsSame(r, root)) || (IsUnc(root) && fileSystem.DirectoryExists(root));
        if (rootPresent && (!onBackupDrive || OriginalStillThere(original, root)))
            return new(TargetStatus.SamePath, original);

        // 3) Similar: the same folder structure on another drive (D:\Games\X -> E:\Games\X).
        var relative = original[root.Length..].TrimStart('\\', '/');
        if (relative.Length == 0) return new(TargetStatus.NeedsChoice, null);

        string? bestRoot = null;
        var bestDepth = 0;
        foreach (var candidate in fixedRoots)
        {
            var depth = ExistingDepth(candidate, relative);
            if (depth > bestDepth)
            {
                bestDepth = depth;
                bestRoot = candidate;
            }
        }

        return bestRoot is null
            ? new(TargetStatus.NeedsChoice, null)
            : new(TargetStatus.Similar, Path.Combine(bestRoot, relative));
    }

    /// <summary>How many leading segments of <paramref name="relative"/> already exist under <paramref name="root"/>.</summary>
    private int ExistingDepth(string root, string relative)
    {
        var segments = relative.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        var depth = 0;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            if (!fileSystem.DirectoryExists(current)) break;
            depth++;
        }
        return depth;
    }

    private bool OriginalStillThere(string original, string root)
    {
        if (fileSystem.DirectoryExists(original)) return true;
        var parent = Path.GetDirectoryName(original);
        return parent is not null && !PathUtil.IsSame(parent, root) && fileSystem.DirectoryExists(parent);
    }

    private static bool IsUnc(string root) => root.StartsWith(@"\\", StringComparison.Ordinal);
}
