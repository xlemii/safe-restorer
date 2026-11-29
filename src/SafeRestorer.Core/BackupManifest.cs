using System.Text.Json;
using System.Text.Json.Serialization;

namespace SafeRestorer.Core;

/// <summary>
/// Describes one backup stored on the external drive. Saved as <c>manifest.json</c>
/// next to the copied data, so the restore phase knows where every folder came from.
/// </summary>
public sealed class BackupManifest
{
    public const int CurrentFormatVersion = 1;
    public const string FileName = "manifest.json";

    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>Last time the backup was updated in place (null for a backup that was never updated).</summary>
    public DateTimeOffset? UpdatedAt { get; set; }
    public string ComputerName { get; set; } = "";
    public string AppVersion { get; set; } = "";

    /// <summary>True once every item finished copying. False means the backup was cancelled or failed.</summary>
    public bool Completed { get; set; }

    public List<BackupItem> Items { get; set; } = [];

    /// <summary>File name (inside the backup folder) of the winget export, if one was made.</summary>
    public string? InstalledAppsFile { get; set; }
    public int InstalledAppsCount { get; set; }

    /// <summary>File name (inside the backup folder) of the text list of all installed programs, if made.</summary>
    public string? ProgramListFile { get; set; }
    public int ProgramListCount { get; set; }

    /// <summary>Browser bookmarks saved as HTML (paths relative to the backup folder).</summary>
    public List<string> BookmarkFiles { get; set; } = [];
    public int BookmarkCount { get; set; }

    [JsonIgnore] public long TotalBytes => Items.Sum(i => i.TotalBytes);
    [JsonIgnore] public int TotalFiles => Items.Sum(i => i.FileCount);
}

/// <summary>One folder the user chose to back up.</summary>
public sealed class BackupItem
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";

    /// <summary>Full path on the old system, e.g. <c>C:\Users\Jan\Desktop\Projects</c>.</summary>
    public string OriginalPath { get; set; } = "";

    /// <summary>Windows known folder the original path lives in (Desktop, Documents…), if any.</summary>
    public KnownFolderId? KnownFolder { get; set; }

    /// <summary>Path relative to <see cref="KnownFolder"/>; empty when the item is the known folder itself.</summary>
    public string RelativePath { get; set; } = "";

    /// <summary>Where the copy lives, relative to the backup folder, e.g. <c>data\001_Projects</c>.</summary>
    public string StoredPath { get; set; } = "";

    public long TotalBytes { get; set; }
    public int FileCount { get; set; }
    public bool Completed { get; set; }

    /// <summary>Files the user unticked in the preview before the backup.</summary>
    public int ExcludedCount { get; set; }

    /// <summary>Unticked files (relative paths), so "Same as last backup" can untick them again.</summary>
    public List<string> ExcludedFiles { get; set; } = [];

    /// <summary>Junk files left out automatically (node_modules, Thumbs.db, temp files…).</summary>
    public int JunkCount { get; set; }

    /// <summary>Update only: files that were already up to date and were not copied again.</summary>
    public int UnchangedCount { get; set; }

    /// <summary>Update only: files still in the backup that no longer exist on the computer.</summary>
    public int StaleCount { get; set; }
    public List<SkippedEntry> Skipped { get; set; } = [];
}

/// <summary>A file or folder that was not copied, with the reason.</summary>
public sealed record SkippedEntry(string Path, string Reason);

public static class ManifestSerializer
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Save(BackupManifest manifest, string backupDirectory)
    {
        var path = Path.Combine(backupDirectory, BackupManifest.FileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(manifest, Options));
        File.Move(tmp, path, overwrite: true);
    }

    public static BackupManifest Load(string manifestPath)
    {
        var manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifestPath), Options)
            ?? throw new InvalidDataException("Empty manifest.");
        if (manifest.FormatVersion > BackupManifest.CurrentFormatVersion)
            throw new InvalidDataException(
                $"This backup was made by a newer version of Safe Restorer (format {manifest.FormatVersion}).");
        return manifest;
    }
}
