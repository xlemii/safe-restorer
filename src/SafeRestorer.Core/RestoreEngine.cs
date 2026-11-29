namespace SafeRestorer.Core;

public enum ConflictPolicy
{
    /// <summary>Identical files are skipped; different ones are saved next to the existing file with a suffix.</summary>
    KeepBoth,
    /// <summary>Different files replace the existing ones.</summary>
    Overwrite,
    /// <summary>Any existing file is left untouched.</summary>
    SkipExisting,
}

/// <param name="ExcludedFiles">Paths relative to the backed-up folder that the user unticked; they are not restored.</param>
public sealed record RestoreJob(BackupItem Item, string TargetPath, IReadOnlySet<string>? ExcludedFiles = null);

public sealed class RestoreResult
{
    public int Copied { get; set; }
    public int Identical { get; set; }
    public int Renamed { get; set; }
    public int Overwritten { get; set; }
    public int SkippedExisting { get; set; }
    public List<SkippedEntry> Errors { get; } = [];
    public bool Cancelled { get; set; }

    /// <summary>True when some files failed with "access denied" (e.g. Program Files without admin rights).</summary>
    public bool AccessDenied { get; set; }

    /// <summary>Path of the restore log on the drive, or null when it could not be written.</summary>
    public string? LogPath { get; set; }

    /// <summary>The backup drive (or the target drive) disappeared and the restore stopped.</summary>
    public bool DriveLost { get; set; }
}

public sealed class RestoreEngine
{
    /// <summary>Checks that a drive is still connected (replaceable in tests).</summary>
    internal Func<string, bool> DriveAvailable { get; init; } = DriveCheck.IsAvailable;

    /// <summary>FAT32 stores modification time with 2 s precision.</summary>
    private static readonly TimeSpan TimeTolerance = TimeSpan.FromSeconds(2);

    public async Task<RestoreResult> RunAsync(string backupDirectory, IReadOnlyList<RestoreJob> jobs,
        ConflictPolicy policy, string conflictSuffix, IProgress<CopyProgress>? progress = null,
        CancellationToken ct = default, bool verify = false)
    {
        var result = new RestoreResult();
        var startedAt = DateTimeOffset.Now;
        var scans = new List<(RestoreJob Job, ScanResult Scan)>();

        await Task.Run(() =>
        {
            foreach (var job in jobs)
            {
                ct.ThrowIfCancellationRequested();
                var source = Path.Combine(backupDirectory, job.Item.StoredPath);
                if (!Directory.Exists(source))
                {
                    result.Errors.Add(new(job.Item.DisplayName, "missing in backup"));
                    continue;
                }
                var scan = FileScanner.Scan(source, ct);
                if (job.ExcludedFiles is { Count: > 0 } excluded)
                {
                    var kept = scan.Files.Where(f => !excluded.Contains(f.RelativePath)).ToList();
                    scan.ExcludedCount = scan.Files.Count - kept.Count;
                    scan.Files.Clear();
                    scan.Files.AddRange(kept);
                }
                scans.Add((job, scan));
            }
        }, ct);

        var tracker = new ProgressTracker(progress, scans.Sum(s => s.Scan.TotalBytes), scans.Sum(s => s.Scan.Files.Count));

        try
        {
            foreach (var (job, scan) in scans)
            {
                tracker.SetItem(job.Item.DisplayName);
                if (!TryCreateDirectory(job.TargetPath, job.Item.DisplayName, result)) continue;
                foreach (var dir in scan.Directories)
                    TryCreateDirectory(Path.Combine(job.TargetPath, dir), dir, result);

                foreach (var file in scan.Files)
                {
                    ct.ThrowIfCancellationRequested();
                    tracker.StartFile(file.RelativePath);
                    await RestoreFileAsync(file, Path.Combine(job.TargetPath, file.RelativePath), policy,
                        conflictSuffix, result, tracker, verify, backupDirectory, job.TargetPath, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            result.Cancelled = true;
        }
        catch (DriveLostException)
        {
            result.DriveLost = true;
        }

        tracker.Finish();
        result.LogPath = OperationLog.WriteRestoreLog(backupDirectory, jobs, result, policy, startedAt);
        return result;
    }

    private async Task RestoreFileAsync(ScannedFile file, string destination, ConflictPolicy policy,
        string suffix, RestoreResult result, ProgressTracker tracker, bool verify, string backupDirectory, string targetRoot,
        CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var target = destination;

            if (File.Exists(destination))
            {
                if (IsIdentical(file.FullPath, destination))
                {
                    result.Identical++;
                    tracker.FileDone(file.Length);
                    return;
                }

                switch (policy)
                {
                    case ConflictPolicy.SkipExisting:
                        result.SkippedExisting++;
                        tracker.FileDone(file.Length);
                        return;
                    case ConflictPolicy.KeepBoth:
                        target = UniqueName(destination, suffix);
                        break;
                }
            }

            var existed = File.Exists(target);
            await FileCopier.CopyAsync(file.FullPath, target, tracker.AddBytes, ct, verify);
            if (!PathUtil.IsSame(target, destination)) result.Renamed++;
            else if (existed) result.Overwritten++;
            else result.Copied++;
            tracker.FileDone();
        }
        catch (Exception ex) when (DriveCheck.IsFileError(ex))
        {
            if (!DriveAvailable(backupDirectory)) throw new DriveLostException(backupDirectory);
            var targetDrive = Path.GetPathRoot(targetRoot);
            if (targetDrive is not null && !Directory.Exists(targetDrive)) throw new DriveLostException(targetDrive);
            if (ex is UnauthorizedAccessException) result.AccessDenied = true;
            result.Errors.Add(new(destination, ex.Message));
            tracker.FileDone(file.Length);
        }
    }

    private static bool TryCreateDirectory(string path, string label, RestoreResult result)
    {
        try
        {
            Directory.CreateDirectory(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (ex is UnauthorizedAccessException) result.AccessDenied = true;
            result.Errors.Add(new(path, ex.Message));
            return false;
        }
    }

    internal static bool IsIdentical(string a, string b)
    {
        var fa = new FileInfo(a);
        var fb = new FileInfo(b);
        return fa.Length == fb.Length && (fa.LastWriteTimeUtc - fb.LastWriteTimeUtc).Duration() <= TimeTolerance;
    }

    /// <summary><c>photo.jpg</c> → <c>photo (restored).jpg</c>, then <c>photo (restored 2).jpg</c>…</summary>
    internal static string UniqueName(string path, string suffix)
    {
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        var candidate = Path.Combine(dir, $"{name} ({suffix}){ext}");
        for (var n = 2; File.Exists(candidate); n++)
            candidate = Path.Combine(dir, $"{name} ({suffix} {n}){ext}");
        return candidate;
    }
}
