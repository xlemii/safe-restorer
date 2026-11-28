namespace SafeRestorer.Core;

public sealed record DriveSummary(
    string Root,
    string Label,
    DriveType Type,
    string FileSystem,
    long FreeBytes,
    long TotalBytes,
    bool IsSystem)
{
    public bool IsRemovable => Type == DriveType.Removable;
}

public static class DriveService
{
    public static string SystemRoot => Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

    /// <summary>Ready drives, removable ones first.</summary>
    public static IReadOnlyList<DriveSummary> GetDrives()
    {
        var list = new List<DriveSummary>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is DriveType.CDRom or DriveType.Ram or DriveType.NoRootDirectory) continue;
                list.Add(new DriveSummary(
                    d.RootDirectory.FullName,
                    d.VolumeLabel,
                    d.DriveType,
                    d.DriveFormat,
                    d.AvailableFreeSpace,
                    d.TotalSize,
                    PathUtil.IsSame(d.RootDirectory.FullName, SystemRoot)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Drive vanished or is locked (BitLocker): skip it.
            }
        }

        return list
            .OrderByDescending(d => d.IsRemovable)
            .ThenBy(d => d.IsSystem)
            .ThenBy(d => d.Root, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
