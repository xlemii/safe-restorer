namespace SafeRestorer.Core;

public sealed record SpaceShortage(string Drive, long NeededBytes, long FreeBytes);

/// <summary>Checks whether the restore targets have enough free space, per drive.</summary>
public static class SpaceCheck
{
    /// <summary>Free bytes on the drive of a path, or null when unknown (network path, missing drive…).</summary>
    public static long? FreeBytes(string drive)
    {
        try
        {
            var info = new DriveInfo(drive);
            return info.IsReady ? info.AvailableFreeSpace : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Drives that would not fit the given amounts (targets on the same drive are added up).</summary>
    public static IReadOnlyList<SpaceShortage> FindShortages(IEnumerable<(string TargetPath, long Bytes)> targets,
        Func<string, long?> freeBytes)
    {
        return targets
            .Select(t => (Drive: Path.GetPathRoot(t.TargetPath) ?? "", t.Bytes))
            .Where(t => t.Drive.Length > 0)
            .GroupBy(t => t.Drive, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Drive: g.Key, Needed: g.Sum(t => t.Bytes), Free: freeBytes(g.Key)))
            .Where(g => g.Free is { } free && g.Needed + BackupEngine.SpaceMargin > free)
            .Select(g => new SpaceShortage(g.Drive, g.Needed, g.Free!.Value))
            .ToList();
    }
}
