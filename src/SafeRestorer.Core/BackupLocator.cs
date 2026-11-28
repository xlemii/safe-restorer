namespace SafeRestorer.Core;

public sealed record BackupEntry(string Directory, BackupManifest Manifest);

/// <summary>Finds backups made by Safe Restorer on drives or in a chosen folder.</summary>
public static class BackupLocator
{
    /// <summary>
    /// Accepts a drive root, the <c>SafeRestorer</c> folder, the <c>backups</c> folder or a single backup folder.
    /// </summary>
    public static IReadOnlyList<BackupEntry> Find(string path)
    {
        var candidates = new List<string>();
        if (File.Exists(Path.Combine(path, BackupManifest.FileName)))
            candidates.Add(path);

        foreach (var parent in new[]
                 {
                     Path.Combine(path, BackupEngine.AppFolderName, BackupEngine.BackupsFolderName),
                     Path.Combine(path, BackupEngine.BackupsFolderName),
                     path,
                 })
        {
            if (!Directory.Exists(parent)) continue;
            try
            {
                candidates.AddRange(Directory.EnumerateDirectories(parent)
                    .Where(d => File.Exists(Path.Combine(d, BackupManifest.FileName))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Unreadable folder: ignore.
            }
        }

        var result = new List<BackupEntry>();
        foreach (var dir in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                result.Add(new BackupEntry(dir, ManifestSerializer.Load(Path.Combine(dir, BackupManifest.FileName))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                           or System.Text.Json.JsonException)
            {
                // Not a valid manifest: skip.
            }
        }

        return result.OrderByDescending(b => b.Manifest.CreatedAt).ToList();
    }

    /// <summary>Looks for backups on every ready drive except the system drive.</summary>
    public static IReadOnlyList<BackupEntry> FindOnAllDrives() =>
        DriveService.GetDrives()
            .Where(d => !d.IsSystem)
            .SelectMany(d => Find(d.Root))
            .OrderByDescending(b => b.Manifest.CreatedAt)
            .ToList();
}
