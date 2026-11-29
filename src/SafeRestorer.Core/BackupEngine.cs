using System.Reflection;

namespace SafeRestorer.Core;

public sealed class BackupOptions
{
    public required IReadOnlyList<string> Folders { get; init; }

    /// <summary>Drive root or folder chosen by the user; backups go to <c>&lt;root&gt;\SafeRestorer\backups</c>.</summary>
    public required string DestinationRoot { get; init; }

    public string Name { get; init; } = "";
    public bool ExportInstalledApps { get; init; }

    /// <summary>Also write a Notepad-readable list of every installed program (read-only, nothing is removed).</summary>
    public bool ExportProgramList { get; init; }
    public ProgramListLabels ProgramListLabels { get; init; } = ProgramListLabels.English;

    /// <summary>Full paths of files the user unticked in the preview; they are not copied.</summary>
    public IReadOnlySet<string> ExcludedFiles { get; init; } = new HashSet<string>();

    /// <summary>Leave out junk such as node_modules, Thumbs.db and temp files (see <see cref="JunkFilter"/>).</summary>
    public bool SkipJunk { get; init; }
}

public sealed record PlannedFolder(string Path, ScanResult Scan, KnownFolderId? KnownFolder, string RelativePath);

public sealed class BackupPlan
{
    public required BackupOptions Options { get; init; }
    public required IReadOnlyList<PlannedFolder> Folders { get; init; }
    public long TotalBytes => Folders.Sum(f => f.Scan.TotalBytes);
    public int TotalFiles => Folders.Sum(f => f.Scan.Files.Count);

    /// <summary>Free space on the destination, or -1 when unknown.</summary>
    public long FreeBytes { get; init; } = -1;
    public string? FileSystem { get; init; }
    public bool IsFat32 => string.Equals(FileSystem, "FAT32", StringComparison.OrdinalIgnoreCase);

    /// <summary>Files bigger than FAT32 allows (4 GB - 1 B); they will be skipped.</summary>
    public IReadOnlyList<ScannedFile> TooLargeForFat32 =>
        IsFat32 ? Folders.SelectMany(f => f.Scan.Files).Where(f => f.Length > BackupEngine.Fat32MaxFileSize).ToList() : [];

    /// <summary>Bytes that will really be written (FAT32-skipped files excluded).</summary>
    public long BytesToWrite => TotalBytes - TooLargeForFat32.Sum(f => f.Length);

    public bool EnoughSpace => FreeBytes < 0 || FreeBytes >= BytesToWrite + BackupEngine.SpaceMargin;
}

public sealed class BackupResult
{
    public required string BackupDirectory { get; init; }
    public required BackupManifest Manifest { get; init; }
    public bool Cancelled { get; init; }
    public WingetExportResult? Winget { get; init; }

    /// <summary>Number of programs written to the list, or null when the list was not requested.</summary>
    public int? ProgramListCount { get; init; }
    public string? ProgramListError { get; init; }

    /// <summary>Path of backup-log.txt, or null when it could not be written.</summary>
    public string? LogPath { get; init; }
    public int SkippedCount => Manifest.Items.Sum(i => i.Skipped.Count);
}

public enum ValidationProblemKind
{
    NoFolders,
    FolderMissing,
    FolderInsideDestination,
    DestinationInsideFolder,
    Overlapping,
    DestinationMissing,
}

public sealed record ValidationProblem(ValidationProblemKind Kind, string Path, string? OtherPath = null);

public sealed class BackupEngine(
    IKnownFolderProvider knownFolders,
    IWingetService? winget = null,
    IInstalledProgramsSource? programs = null)
{
    public const long Fat32MaxFileSize = uint.MaxValue; // 4 GB - 1 B
    public const long SpaceMargin = 16L * 1024 * 1024;
    public const string AppFolderName = "SafeRestorer";
    public const string BackupsFolderName = "backups";
    public const string DataFolderName = "data";
    public const string WingetFileName = "winget-apps.json";
    public const string ReasonFat32 = "fat32";

    public static string AppVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static IReadOnlyList<ValidationProblem> Validate(IReadOnlyList<string> folders, string? destination)
    {
        var problems = new List<ValidationProblem>();
        if (folders.Count == 0) problems.Add(new(ValidationProblemKind.NoFolders, ""));
        if (string.IsNullOrWhiteSpace(destination) || !Directory.Exists(destination))
            problems.Add(new(ValidationProblemKind.DestinationMissing, destination ?? ""));

        for (var i = 0; i < folders.Count; i++)
        {
            var folder = folders[i];
            if (!Directory.Exists(folder))
            {
                problems.Add(new(ValidationProblemKind.FolderMissing, folder));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(destination))
            {
                if (PathUtil.IsSameOrInside(destination, folder))
                    problems.Add(new(ValidationProblemKind.DestinationInsideFolder, folder, destination));
                else if (PathUtil.IsSameOrInside(folder, destination))
                    problems.Add(new(ValidationProblemKind.FolderInsideDestination, folder, destination));
            }

            for (var j = 0; j < folders.Count; j++)
            {
                if (i != j && PathUtil.IsSameOrInside(folder, folders[j]) && (j < i || !PathUtil.IsSame(folder, folders[j])))
                    problems.Add(new(ValidationProblemKind.Overlapping, folder, folders[j]));
            }
        }

        return problems;
    }

    /// <summary>
    /// Scans the selected folders and checks the destination (space, file system).
    /// <paramref name="cachedScans"/> (keyed by normalized path) lets the UI reuse scans it already made.
    /// </summary>
    public Task<BackupPlan> PlanAsync(BackupOptions options, CancellationToken ct = default,
        IReadOnlyDictionary<string, ScanResult>? cachedScans = null) => Task.Run(() =>
    {
        var planned = new List<PlannedFolder>();
        foreach (var folder in options.Folders)
        {
            ct.ThrowIfCancellationRequested();
            var path = PathUtil.Normalize(folder);
            var match = KnownFolderMatcher.Match(path, knownFolders);
            var scan = cachedScans is not null && cachedScans.TryGetValue(path, out var cached)
                ? cached
                : FileScanner.Scan(path, ct);
            scan = WithoutExcluded(scan, options.ExcludedFiles);
            if (options.SkipJunk) scan = JunkFilter.WithoutJunk(scan);
            planned.Add(new(path, scan, match?.Id, match?.RelativePath ?? ""));
        }

        long free = -1;
        string? fs = null;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(PathUtil.Normalize(options.DestinationRoot))!);
            if (drive.IsReady)
            {
                free = drive.AvailableFreeSpace;
                fs = drive.DriveFormat;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // Network folders etc.: unknown space, just try.
        }

        return new BackupPlan { Options = options, Folders = planned, FreeBytes = free, FileSystem = fs };
    }, ct);

    /// <summary>Copy of the scan without the files the user unticked (the original stays untouched).</summary>
    internal static ScanResult WithoutExcluded(ScanResult scan, IReadOnlySet<string> excluded)
    {
        if (excluded.Count == 0) return scan;
        var filtered = new ScanResult { Root = scan.Root, ExcludedCount = 0 };
        filtered.Directories.AddRange(scan.Directories);
        filtered.Skipped.AddRange(scan.Skipped);
        foreach (var file in scan.Files)
        {
            if (excluded.Contains(file.FullPath))
            {
                filtered.ExcludedCount++;
                filtered.ExcludedPaths.Add(file.RelativePath);
            }
            else
            {
                filtered.Files.Add(file);
            }
        }
        return filtered;
    }

    public async Task<BackupResult> RunAsync(BackupPlan plan, IProgress<CopyProgress>? progress = null,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.Now;
        var backupDir = CreateBackupDirectory(plan.Options.DestinationRoot, plan.Options.Name, now);
        var manifest = new BackupManifest
        {
            Name = string.IsNullOrWhiteSpace(plan.Options.Name) ? now.ToString("yyyy-MM-dd HH:mm") : plan.Options.Name.Trim(),
            CreatedAt = now,
            ComputerName = Environment.MachineName,
            AppVersion = AppVersion,
        };

        for (var i = 0; i < plan.Folders.Count; i++)
        {
            var folder = plan.Folders[i];
            var id = (i + 1).ToString("000");
            var name = PathUtil.DisplayName(folder.Path);
            manifest.Items.Add(new BackupItem
            {
                Id = id,
                DisplayName = name,
                OriginalPath = folder.Path,
                KnownFolder = folder.KnownFolder,
                RelativePath = folder.RelativePath,
                StoredPath = Path.Combine(DataFolderName, $"{id}_{PathUtil.SafeName(name)}"),
                Skipped = [.. folder.Scan.Skipped],
                ExcludedCount = folder.Scan.ExcludedCount,
                ExcludedFiles = [.. folder.Scan.ExcludedPaths],
                JunkCount = folder.Scan.JunkCount,
            });
        }
        ManifestSerializer.Save(manifest, backupDir);

        var tracker = new ProgressTracker(progress, plan.BytesToWrite, plan.TotalFiles);
        WingetExportResult? wingetResult = null;
        int? programListCount = null;
        string? programListError = null;
        var cancelled = false;

        try
        {
            if (plan.Options.ExportInstalledApps && winget is not null)
            {
                tracker.SetItem("winget");
                tracker.StartFile(WingetFileName);
                wingetResult = await winget.ExportAsync(Path.Combine(backupDir, WingetFileName), ct);
                if (wingetResult.Success)
                {
                    manifest.InstalledAppsFile = WingetFileName;
                    manifest.InstalledAppsCount = wingetResult.PackageCount;
                    ManifestSerializer.Save(manifest, backupDir);
                }
            }

            if (plan.Options.ExportProgramList && programs is not null)
            {
                tracker.SetItem("programs");
                tracker.StartFile(plan.Options.ProgramListLabels.FileName);
                try
                {
                    var list = await Task.Run(programs.Read, ct);
                    var wingetIds = manifest.InstalledAppsFile is { } appsFile
                        ? WingetService.ReadPackages(Path.Combine(backupDir, appsFile)).Select(p => p.Id).ToList()
                        : [];
                    ProgramListWriter.Write(Path.Combine(backupDir, plan.Options.ProgramListLabels.FileName), list,
                        wingetIds, plan.Options.ProgramListLabels, manifest.ComputerName, manifest.CreatedAt);
                    manifest.ProgramListFile = plan.Options.ProgramListLabels.FileName;
                    manifest.ProgramListCount = list.Count;
                    programListCount = list.Count;
                    ManifestSerializer.Save(manifest, backupDir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    programListError = ex.Message;
                }
            }

            for (var i = 0; i < plan.Folders.Count; i++)
            {
                await CopyFolderAsync(plan.Folders[i], manifest.Items[i], backupDir, plan.IsFat32, tracker, ct);
                manifest.Items[i].Completed = true;
                ManifestSerializer.Save(manifest, backupDir);
            }

            manifest.Completed = true;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        tracker.Finish();
        ManifestSerializer.Save(manifest, backupDir);
        var log = OperationLog.WriteBackupLog(backupDir, manifest, cancelled, DateTimeOffset.Now, wingetResult,
            programListCount, programListError);
        return new BackupResult { BackupDirectory = backupDir, Manifest = manifest, Cancelled = cancelled, Winget = wingetResult,
            ProgramListCount = programListCount, ProgramListError = programListError, LogPath = log,
        };
    }

    private static async Task CopyFolderAsync(PlannedFolder folder, BackupItem item, string backupDir, bool fat32,
        ProgressTracker tracker, CancellationToken ct)
    {
        tracker.SetItem(item.DisplayName);
        var targetRoot = Path.Combine(backupDir, item.StoredPath);
        Directory.CreateDirectory(targetRoot);
        foreach (var dir in folder.Scan.Directories)
            Directory.CreateDirectory(Path.Combine(targetRoot, dir));

        foreach (var file in folder.Scan.Files)
        {
            ct.ThrowIfCancellationRequested();
            tracker.StartFile(file.RelativePath);

            if (fat32 && file.Length > Fat32MaxFileSize)
            {
                item.Skipped.Add(new(file.RelativePath, ReasonFat32));
                tracker.FileDone();
                continue;
            }

            try
            {
                var destination = Path.Combine(targetRoot, file.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await FileCopier.CopyAsync(file.FullPath, destination, tracker.AddBytes, ct);
                item.FileCount++;
                item.TotalBytes += file.Length;
                tracker.FileDone();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                item.Skipped.Add(new(file.RelativePath, ex.Message));
                tracker.FileDone();
            }
        }
    }

    private static string CreateBackupDirectory(string destinationRoot, string name, DateTimeOffset now)
    {
        var parent = Path.Combine(destinationRoot, AppFolderName, BackupsFolderName);
        var stamp = now.ToString("yyyy-MM-dd_HHmm");
        var baseName = string.IsNullOrWhiteSpace(name) ? stamp : $"{stamp}_{PathUtil.SafeName(name)}";
        var path = Path.Combine(parent, baseName);
        for (var n = 2; Directory.Exists(path); n++)
            path = Path.Combine(parent, $"{baseName}_{n}");
        Directory.CreateDirectory(path);
        return path;
    }
}
