using System.Text;

namespace SafeRestorer.Core;

/// <summary>
/// Plain-text logs written next to the backup on the drive, so skipped files and errors can be checked
/// later, even after the app was closed. Writing a log never breaks the backup or restore itself.
/// </summary>
public static class OperationLog
{
    public const string BackupLogName = "backup-log.txt";

    public static string ReasonText(string reason) => reason switch
    {
        FileScanner.ReasonLink => "link or junction (skipped on purpose)",
        BackupEngine.ReasonFat32 => "larger than 4 GB, does not fit on FAT32",
        FileCopier.ReasonChecksum => "checksum mismatch after copying (the copy was removed, try again)",
        _ when reason.StartsWith(FileScanner.ReasonAccess, StringComparison.Ordinal) => "access denied",
        _ => reason,
    };

    public static string? WriteBackupLog(string backupDir, BackupManifest manifest, bool cancelled, DateTimeOffset finishedAt,
        WingetExportResult? winget, int? programListCount, string? programListError)
    {
        var sb = new StringBuilder();
        Header(sb, $"Safe Restorer {manifest.AppVersion} – backup log");
        Line(sb, "Backup", manifest.Name);
        Line(sb, "Computer", manifest.ComputerName);
        Line(sb, "Created", manifest.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        if (manifest.UpdatedAt is { } updated) Line(sb, "Updated", updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        Line(sb, "Finished", finishedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        Line(sb, "Status", cancelled ? "CANCELLED – the backup is incomplete" : "completed");
        Line(sb, "Total", $"{Files(manifest.TotalFiles)}, {PathUtil.FormatBytes(manifest.TotalBytes)}");
        sb.Append("\r\n");

        Section(sb, "Folders");
        foreach (var item in manifest.Items)
        {
            sb.Append($"[{item.Id}] {item.DisplayName}\r\n");
            Line(sb, "  From", item.OriginalPath);
            Line(sb, "  Saved as", item.StoredPath);
            Line(sb, "  Copied", $"{Files(item.FileCount)}, {PathUtil.FormatBytes(item.TotalBytes)}{(item.Completed ? "" : " (not finished)")}");
            if (item.ExcludedCount > 0) Line(sb, "  Unticked", Files(item.ExcludedCount));
            if (item.JunkCount > 0) Line(sb, "  Junk", $"{Files(item.JunkCount)} left out");
            if (item.UnchangedCount > 0) Line(sb, "  Unchanged", $"{Files(item.UnchangedCount)} (already up to date)");
            if (item.StaleCount > 0) Line(sb, "  Only in backup", $"{Files(item.StaleCount)} (deleted from the computer, kept in the backup)");
            if (item.Skipped.Count > 0) Line(sb, "  Skipped", $"{item.Skipped.Count:N0} (see below)");
            sb.Append("\r\n");
        }

        var skipped = manifest.Items.SelectMany(i => i.Skipped.Select(s => (i.Id, s))).ToList();
        Section(sb, $"Skipped files and folders ({skipped.Count:N0})");
        if (skipped.Count == 0) sb.Append("none\r\n");
        foreach (var (id, s) in skipped) sb.Append($"[{id}] {s.Path} – {ReasonText(s.Reason)}\r\n");
        sb.Append("\r\n");

        Section(sb, "Programs");
        if (programListCount is { } count) sb.Append($"Notepad list: {manifest.ProgramListFile} ({count:N0} programs)\r\n");
        else if (programListError is not null) sb.Append($"Notepad list: failed – {programListError}\r\n");
        else sb.Append("Notepad list: not requested\r\n");
        sb.Append(manifest.BookmarkFiles.Count > 0
            ? $"Bookmarks: {manifest.BookmarkFiles.Count} HTML files ({manifest.BookmarkCount:N0} links) in {BrowserBookmarks.FolderName}\r\n"
            : "Bookmarks: not saved\r\n");
        if (winget is null) sb.Append("winget list: not requested\r\n");
        else if (winget.Success) sb.Append($"winget list: {manifest.InstalledAppsFile} ({winget.PackageCount:N0} packages)\r\n");
        else sb.Append($"winget list: failed – {winget.Message}\r\n");

        return TryWrite(Path.Combine(backupDir, BackupLogName), sb);
    }

    public static string? WriteRestoreLog(string backupDir, IReadOnlyList<RestoreJob> jobs, RestoreResult result,
        ConflictPolicy policy, DateTimeOffset startedAt)
    {
        var sb = new StringBuilder();
        Header(sb, "Safe Restorer – restore log");
        Line(sb, "Computer", Environment.MachineName);
        Line(sb, "Started", startedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        Line(sb, "Finished", DateTimeOffset.Now.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        Line(sb, "Status", result.Cancelled ? "CANCELLED – not everything was restored" : "completed");
        Line(sb, "Existing files", policy switch
        {
            ConflictPolicy.Overwrite => "replaced with the backup version",
            ConflictPolicy.SkipExisting => "left alone",
            _ => "kept; different ones saved alongside",
        });
        Line(sb, "Copied", $"{result.Copied:N0}");
        Line(sb, "Identical", $"{result.Identical:N0} (skipped)");
        Line(sb, "Saved alongside", $"{result.Renamed:N0}");
        Line(sb, "Replaced", $"{result.Overwritten:N0}");
        Line(sb, "Left alone", $"{result.SkippedExisting:N0}");
        sb.Append("\r\n");

        Section(sb, "Folders");
        foreach (var job in jobs)
        {
            sb.Append($"[{job.Item.Id}] {job.Item.DisplayName}\r\n");
            Line(sb, "  To", job.TargetPath);
            if (job.ExcludedFiles is { Count: > 0 } ex) Line(sb, "  Unticked", $"{Files(ex.Count)} not restored");
        }
        sb.Append("\r\n");

        Section(sb, $"Errors ({result.Errors.Count:N0})");
        if (result.Errors.Count == 0) sb.Append("none\r\n");
        foreach (var e in result.Errors) sb.Append($"{e.Path} – {ReasonText(e.Reason)}\r\n");
        if (result.AccessDenied) sb.Append("\r\nSome locations need administrator rights.\r\n");

        return TryWrite(Path.Combine(backupDir, $"restore-log-{startedAt.ToLocalTime():yyyy-MM-dd_HHmmss}.txt"), sb);
    }

    private static string Files(int count) => count == 1 ? "1 file" : $"{count:N0} files";

    private static void Header(StringBuilder sb, string title)
    {
        sb.Append(title).Append("\r\n");
        sb.Append(new string('=', title.Length)).Append("\r\n\r\n");
    }

    private static void Section(StringBuilder sb, string title)
    {
        sb.Append(title).Append("\r\n");
        sb.Append(new string('-', title.Length)).Append("\r\n");
    }

    private static void Line(StringBuilder sb, string label, string value) =>
        sb.Append($"{label + ":",-18}{value}\r\n");

    /// <summary>Returns the path, or null when the drive is read-only or full (the log is optional).</summary>
    private static string? TryWrite(string path, StringBuilder sb)
    {
        try
        {
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
