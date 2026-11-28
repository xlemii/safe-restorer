using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows.Input;
using SafeRestorer.App.Infrastructure;
using SafeRestorer.Core;

namespace SafeRestorer.App.ViewModels;

public sealed class FolderRowVm : ObservableObject
{
    private ScanResult? _scan;
    private bool _isScanning = true;
    private bool _scanFailed;

    public FolderRowVm(string path, IKnownFolderProvider knownFolders)
    {
        Path = PathUtil.Normalize(path);
        Name = PathUtil.DisplayName(Path);
        var match = KnownFolderMatcher.Match(Path, knownFolders);
        Known = match?.Id;
        Relative = match?.RelativePath ?? "";
    }

    public string Path { get; }
    public string Name { get; }
    public KnownFolderId? Known { get; }
    public string Relative { get; }
    public CancellationTokenSource Cts { get; } = new();

    public bool IsProgramFiles => Known is KnownFolderId.ProgramFiles or KnownFolderId.ProgramFilesX86;
    public string Glyph => KnownFolderNames.Glyph(Known is not null && Relative.Length == 0 ? Known : null);

    public ScanResult? Scan
    {
        get => _scan;
        set
        {
            Set(ref _scan, value);
            _files = null;
            Excluded.Clear();
            Raise(nameof(SizeText));
            Raise(nameof(CanShowFiles));
            RaiseFiles();
        }
    }

    public bool IsScanning { get => _isScanning; set { Set(ref _isScanning, value); Raise(nameof(SizeText)); Raise(nameof(CanShowFiles)); } }
    public bool ScanFailed { get => _scanFailed; set { Set(ref _scanFailed, value); Raise(nameof(SizeText)); } }

    // ---- File preview (names and formats of the files inside the folder) ----
    public const int MaxPreviewFiles = 2000;
    private bool _showFiles;
    private IReadOnlyList<FileRowVm>? _files;

    public bool CanShowFiles => Scan is not null && !IsScanning;
    public bool ShowFiles { get => _showFiles; set { if (Set(ref _showFiles, value)) RaiseFiles(); } }

    /// <summary>Sorted by path; built lazily the first time the preview is opened.</summary>
    public IReadOnlyList<FileRowVm> Files => !ShowFiles || Scan is null
        ? []
        : _files ??= Scan.Files
            .OrderBy(f => f.RelativePath, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxPreviewFiles)
            .Select(f => new FileRowVm(f, !Excluded.Contains(f.FullPath), OnFileToggled))
            .ToList();

    /// <summary>Full paths of files the user unticked; they are left out of the backup.</summary>
    public HashSet<string> Excluded { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int ExcludedCount => Excluded.Count;
    public bool HasExcluded => Excluded.Count > 0;
    public IEnumerable<ScannedFile> IncludedFiles => Scan?.Files.Where(f => !Excluded.Contains(f.FullPath)) ?? [];
    public long IncludedBytes => IncludedFiles.Sum(f => f.Length);

    public void IncludeAll()
    {
        Excluded.Clear();
        if (_files is not null)
            foreach (var f in _files) f.SetIncludedSilently(true);
        OnExclusionChanged();
    }

    private void OnFileToggled(FileRowVm file)
    {
        if (file.IsIncluded) Excluded.Remove(file.FullPath);
        else Excluded.Add(file.FullPath);
        OnExclusionChanged();
    }

    private void OnExclusionChanged()
    {
        Raise(nameof(ExcludedCount));
        Raise(nameof(HasExcluded));
        Raise(nameof(SizeText));
    }

    public bool HasNoFiles => ShowFiles && Scan is { Files.Count: 0 };

    /// <summary>"JPG 120 · PNG 30 · MP4 4 · other 7".</summary>
    public string FormatSummary
    {
        get
        {
            if (Scan is null || Scan.Files.Count == 0) return "";
            var groups = Scan.Files
                .GroupBy(f => FileRowVm.FormatOf(f.RelativePath))
                .OrderByDescending(g => g.Count())
                .ToList();
            var parts = groups.Take(8).Select(g => $"{g.Key} {g.Count():N0}").ToList();
            var rest = groups.Skip(8).Sum(g => g.Count());
            if (rest > 0) parts.Add($"{Loc.Instance["B_FormatsOther"]} {rest:N0}");
            return string.Join("  ·  ", parts);
        }
    }

    public string MoreFilesText => Scan is { } scan && scan.Files.Count > MaxPreviewFiles
        ? Loc.Instance.Format("B_FilesMore", MaxPreviewFiles, scan.Files.Count)
        : "";

    private void RaiseFiles()
    {
        Raise(nameof(Files));
        Raise(nameof(HasNoFiles));
        Raise(nameof(FormatSummary));
        Raise(nameof(MoreFilesText));
    }

    public string SizeText =>
        IsScanning ? Loc.Instance["B_Scanning"]
        : ScanFailed || Scan is null ? Loc.Instance["B_ScanFailed"]
        : Loc.Instance.Format("B_FilesFmt", PathUtil.FormatBytes(IncludedBytes), Scan.Files.Count - Excluded.Count)
          + (Excluded.Count > 0 ? " " + Loc.Instance.Format("B_ExcludedFmt", Excluded.Count) : "");

    public string MappingText => Known is { } id
        ? Loc.Instance.Format("B_ReturnsTo", KnownFolderNames.Name(id) + (Relative.Length > 0 ? "\\" + Relative : ""))
        : Loc.Instance["B_SamePath"];
}

/// <summary>One file in the folder preview: name (with subfolder), format and size.</summary>
public sealed class FileRowVm(ScannedFile file, bool included, Action<FileRowVm> toggled) : ObservableObject
{
    private bool _isIncluded = included;

    public ScannedFile File { get; } = file;

    /// <summary>Ticked = goes into the backup.</summary>
    public bool IsIncluded
    {
        get => _isIncluded;
        set { if (Set(ref _isIncluded, value)) toggled(this); }
    }

    internal void SetIncludedSilently(bool value)
    {
        _isIncluded = value;
        Raise(nameof(IsIncluded));
    }

    public string FullPath => File.FullPath;
    public string Name => File.RelativePath;
    public string Format => FormatOf(File.RelativePath);
    public string SizeText => PathUtil.FormatBytes(File.Length);

    /// <summary>Upper-case extension without the dot ("JPG"), or a localized "no extension".</summary>
    public static string FormatOf(string path)
    {
        var ext = System.IO.Path.GetExtension(path);
        return ext.Length > 1 ? ext[1..].ToUpperInvariant() : Loc.Instance["B_NoExt"];
    }
}

public sealed class DriveRowVm(string path, DriveSummary? drive, bool isCustom) : ObservableObject
{
    public string Path { get; } = path;
    public DriveSummary? Drive { get; } = drive;
    public bool IsCustom { get; } = isCustom;
    public bool IsSystem => Drive?.IsSystem == true && PathUtil.IsSameOrInside(Path, Drive.Root);

    public string Title => IsCustom || Drive is null
        ? Path
        : string.IsNullOrWhiteSpace(Drive.Label) ? Drive.Root : $"{Drive.Root}  {Drive.Label}";

    public string TypeText
    {
        get
        {
            var type = IsCustom ? Loc.Instance["Drive_Folder"]
                : Drive?.Type switch
                {
                    DriveType.Removable => Loc.Instance["Drive_Removable"],
                    DriveType.Network => Loc.Instance["Drive_Network"],
                    _ => Loc.Instance["Drive_Fixed"],
                };
            return IsSystem ? $"{type} · {Loc.Instance["Drive_System"]}" : type;
        }
    }

    public string SpaceText => Drive is null ? "" :
        Loc.Instance.Format("Drive_FreeFmt", PathUtil.FormatBytes(Drive.FreeBytes), PathUtil.FormatBytes(Drive.TotalBytes)) +
        (string.IsNullOrEmpty(Drive.FileSystem) ? "" : " · " + Drive.FileSystem);

    public double UsedPercent => Drive is null || Drive.TotalBytes == 0 ? 0 : 100.0 * (Drive.TotalBytes - Drive.FreeBytes) / Drive.TotalBytes;

    public string Glyph => IsCustom ? "" : Drive?.Type switch
    {
        DriveType.Removable => "",
        DriveType.Network => "",
        _ => "",
    };
}

public sealed record Notice(string Text, bool IsError);

public sealed class QuickFolderVm(KnownFolderId id) : ObservableObject
{
    public KnownFolderId Id { get; } = id;
    public string Name => KnownFolderNames.Name(Id);
    public string Glyph => KnownFolderNames.Glyph(Id);
}

public sealed class BackupViewModel : ObservableObject
{
    private readonly IKnownFolderProvider _knownFolders = new WindowsKnownFolderProvider();
    private readonly AppSettings _settings;
    private DriveRowVm? _selectedDrive;
    private string _name = "";
    private bool _exportApps = true;
    private bool _wingetAvailable = true;
    private bool _copySelf = true;
    private bool _exportProgramList = true;
    private PageState _state = PageState.Edit;
    private CancellationTokenSource? _cts;
    private BackupResult? _result;
    private (bool Done, string? Error)? _selfCopy;

    public BackupViewModel(AppSettings settings)
    {
        _settings = settings;
        UseLastCommand = new AsyncCommand(UseLastSelectionAsync);
        OpenFileCommand = new RelayCommand(p => { if (p is FileRowVm f) Dialogs.OpenFile(f.FullPath); });
        IncludeAllCommand = new RelayCommand(p => { if (p is FolderRowVm row) row.IncludeAll(); });
        Folders.CollectionChanged += (_, _) => Revalidate();
        AddFolderCommand = new RelayCommand(AddFolders);
        QuickAddCommand = new RelayCommand(p => { if (p is QuickFolderVm q && _knownFolders.GetPath(q.Id) is { } path) AddFolder(path); });
        RemoveFolderCommand = new RelayCommand(p => { if (p is FolderRowVm row) { row.Cts.Cancel(); Folders.Remove(row); } });
        RefreshDrivesCommand = new RelayCommand(RefreshDrives);
        PickDestinationCommand = new RelayCommand(PickDestination);
        StartCommand = new AsyncCommand(StartAsync, () => CanStart);
        CancelCommand = new RelayCommand(Cancel);
        OpenBackupCommand = new RelayCommand(() => { if (_result is not null) Dialogs.OpenInExplorer(_result.BackupDirectory); });
        NewBackupCommand = new RelayCommand(() => { State = PageState.Edit; RefreshDrives(); });

        Loc.Instance.LanguageChanged += RefreshTexts;
        RefreshDrives();
        _ = Task.Run(WingetService.IsAvailable).ContinueWith(t =>
        {
            WingetAvailable = t.Result;
            if (!t.Result) ExportApps = false;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public ObservableCollection<FolderRowVm> Folders { get; } = [];
    public ObservableCollection<DriveRowVm> Drives { get; } = [];
    public ObservableCollection<Notice> Notices { get; } = [];
    public ProgressVm Progress { get; } = new();

    public QuickFolderVm[] QuickFolders { get; } =
    [
        new(KnownFolderId.Desktop), new(KnownFolderId.Documents), new(KnownFolderId.Pictures),
        new(KnownFolderId.Downloads), new(KnownFolderId.Music), new(KnownFolderId.Videos),
    ];

    public ICommand AddFolderCommand { get; }
    public ICommand UseLastCommand { get; }
    public ICommand OpenFileCommand { get; }
    public ICommand IncludeAllCommand { get; }
    public ICommand QuickAddCommand { get; }
    public ICommand RemoveFolderCommand { get; }
    public ICommand RefreshDrivesCommand { get; }
    public ICommand PickDestinationCommand { get; }
    public ICommand StartCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand OpenBackupCommand { get; }
    public ICommand NewBackupCommand { get; }

    public DriveRowVm? SelectedDrive { get => _selectedDrive; set { if (Set(ref _selectedDrive, value)) Revalidate(); } }
    public string Name { get => _name; set => Set(ref _name, value); }
    public bool ExportApps { get => _exportApps; set => Set(ref _exportApps, value); }
    public bool WingetAvailable { get => _wingetAvailable; private set => Set(ref _wingetAvailable, value); }
    public bool CopySelf { get => _copySelf; set => Set(ref _copySelf, value); }
    public bool ExportProgramList { get => _exportProgramList; set => Set(ref _exportProgramList, value); }
    public bool CanCopySelf => AppInfo.IsSingleFile;

    // ---- Preview of the installed programs list (read-only, loaded on first open) ----
    private bool _showPrograms;
    private bool _programsLoading;
    private string _programFilter = "";
    private IReadOnlyList<InstalledProgram>? _allPrograms;

    public bool ShowPrograms
    {
        get => _showPrograms;
        set
        {
            if (Set(ref _showPrograms, value) && value && _allPrograms is null && !_programsLoading)
                _ = LoadProgramsAsync();
        }
    }

    public bool ProgramsLoading { get => _programsLoading; private set => Set(ref _programsLoading, value); }

    public string ProgramFilter
    {
        get => _programFilter;
        set
        {
            if (!Set(ref _programFilter, value)) return;
            Raise(nameof(FilteredPrograms));
            Raise(nameof(NoProgramMatch));
        }
    }

    public IReadOnlyList<InstalledProgram> FilteredPrograms
    {
        get
        {
            if (_allPrograms is null) return [];
            var filter = ProgramFilter.Trim();
            return filter.Length == 0
                ? _allPrograms
                : _allPrograms.Where(p => p.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
                                          p.Publisher.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                    .ToList();
        }
    }

    public bool ProgramsLoaded => _allPrograms is not null;
    public bool NoProgramMatch => _allPrograms is not null && FilteredPrograms.Count == 0;
    public string ProgramPreviewText => _allPrograms is null ? "" : Loc.Instance.Format("B_ProgramPreviewCount", _allPrograms.Count);

    private async Task LoadProgramsAsync()
    {
        ProgramsLoading = true;
        try
        {
            _allPrograms = await Task.Run(new RegistryInstalledProgramsSource().Read);
        }
        finally
        {
            ProgramsLoading = false;
        }
        Raise(nameof(ProgramsLoaded));
        Raise(nameof(FilteredPrograms));
        Raise(nameof(NoProgramMatch));
        Raise(nameof(ProgramPreviewText));
    }

    public PageState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value)) return;
            Raise(nameof(IsEdit));
            Raise(nameof(IsRunning));
            Raise(nameof(IsDone));
        }
    }

    public bool IsEdit => State == PageState.Edit;
    public bool IsRunning => State == PageState.Running;
    public bool IsDone => State == PageState.Done;

    public bool HasFolders => Folders.Count > 0;
    public bool HasDrives => Drives.Count > 0;
    public bool HasProgramFiles => Folders.Any(f => f.IsProgramFiles);
    public bool IsScanning => Folders.Any(f => f.IsScanning);
    public bool CanStart { get; private set; }

    public string SummaryText => Loc.Instance.Format("B_Summary",
        PathUtil.FormatBytes(Folders.Sum(f => f.IncludedBytes)), Folders.Count);

    // Result
    public bool ResultSuccess => _result is { Cancelled: false };
    public string ResultTitle => _result is null ? "" : Loc.Instance[_result.Cancelled ? "R_BackupCancelled" : "R_BackupDone"];
    public ObservableCollection<string> ResultLines { get; } = [];
    public ObservableCollection<ResultLine> SkippedLines { get; } = [];
    public string SkippedHeader => Loc.Instance.Format("R_SkippedHeader", _result?.SkippedCount ?? 0);
    public bool HasSkipped => SkippedLines.Count > 0;

    private void AddFolders()
    {
        foreach (var path in Dialogs.PickFolders(Loc.Instance["Dlg_AddFolders"], multiple: true))
            AddFolder(path);
    }

    public void AddFolder(string path)
    {
        if (Folders.Any(f => PathUtil.IsSame(f.Path, path))) return;
        var row = new FolderRowVm(path, _knownFolders);
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FolderRowVm.IsScanning) or nameof(FolderRowVm.ExcludedCount)) Revalidate();
        };
        Folders.Add(row);
        _ = ScanAsync(row);
    }

    /// <summary>
    /// Adds the folders of the last backup: first those remembered on this computer, otherwise (e.g. right after
    /// a clean install) the ones from the newest backup found on a drive, mapped to this system's paths.
    /// </summary>
    private async Task UseLastSelectionAsync()
    {
        var candidates = _settings.LastFolders.ToList();
        if (candidates.Count == 0)
        {
            var latest = (await Task.Run(BackupLocator.FindOnAllDrives)).FirstOrDefault();
            if (latest is not null)
            {
                var resolver = new PathResolver(_knownFolders, new RealFileSystemProbe(), Path.GetPathRoot(latest.Directory));
                candidates = latest.Manifest.Items
                    .Select(i => resolver.Resolve(i))
                    .Where(t => t.Status is TargetStatus.KnownFolder or TargetStatus.SamePath && t.TargetPath is not null)
                    .Select(t => t.TargetPath!)
                    .ToList();
            }
        }

        if (candidates.Count == 0)
        {
            Dialogs.Info(Loc.Instance["B_NoLast"]);
            return;
        }

        var missing = candidates.Where(c => !Directory.Exists(c)).ToList();
        foreach (var path in candidates.Except(missing)) AddFolder(path);
        if (missing.Count > 0)
            Dialogs.Info(Loc.Instance.Format("B_LastMissing", string.Join("\n", missing)));
    }

    private static async Task ScanAsync(FolderRowVm row)
    {
        try
        {
            row.Scan = await Task.Run(() => FileScanner.Scan(row.Path, row.Cts.Token), row.Cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            row.ScanFailed = true;
        }
        row.IsScanning = false;
    }

    private void RefreshDrives()
    {
        var previous = SelectedDrive?.Path;
        var custom = Drives.Where(d => d.IsCustom).ToList();
        Drives.Clear();
        foreach (var drive in DriveService.GetDrives().Where(d => !d.IsSystem))
            Drives.Add(new DriveRowVm(drive.Root, drive, isCustom: false));
        foreach (var c in custom.Where(c => Directory.Exists(c.Path)))
            Drives.Add(c);

        SelectedDrive = Drives.FirstOrDefault(d => previous is not null && PathUtil.IsSame(d.Path, previous))
                        ?? Drives.FirstOrDefault(d => d.Drive?.IsRemovable == true)
                        ?? Drives.FirstOrDefault();
        Raise(nameof(HasDrives));
    }

    private void PickDestination()
    {
        var picked = Dialogs.PickFolders(Loc.Instance["Dlg_BackupDestination"], multiple: false).FirstOrDefault();
        if (picked is not null) SetDestination(picked);
    }

    public void SetDestination(string folder)
    {
        var path = PathUtil.Normalize(folder);
        var existing = Drives.FirstOrDefault(d => PathUtil.IsSame(d.Path, path));
        if (existing is null)
        {
            var root = Path.GetPathRoot(path);
            var drive = DriveService.GetDrives().FirstOrDefault(d => root is not null && PathUtil.IsSame(d.Root, root));
            existing = drive is not null && PathUtil.IsSame(drive.Root, path)
                ? new DriveRowVm(drive.Root, drive, isCustom: false)
                : new DriveRowVm(path, drive, isCustom: true);
            Drives.Add(existing);
            Raise(nameof(HasDrives));
        }
        SelectedDrive = existing;
    }

    private void Revalidate()
    {
        Notices.Clear();
        var loc = Loc.Instance;
        var folders = Folders.Select(f => f.Path).ToList();

        var blocking = false;
        if (folders.Count > 0 || SelectedDrive is not null)
        {
            foreach (var problem in BackupEngine.Validate(folders, SelectedDrive?.Path))
            {
                if (problem.Kind == ValidationProblemKind.NoFolders) { blocking = true; continue; }
                Notices.Add(new Notice(loc.Format("V_" + problem.Kind, problem.Path, problem.OtherPath), true));
                blocking = true;
            }
        }
        else
        {
            blocking = true;
        }

        if (SelectedDrive?.IsSystem == true)
            Notices.Add(new Notice(loc["B_SystemDriveWarn"], true));

        var drive = SelectedDrive?.Drive;
        if (drive is not null && !IsScanning)
        {
            var files = Folders.SelectMany(f => f.IncludedFiles).ToList();
            var isFat32 = string.Equals(drive.FileSystem, "FAT32", StringComparison.OrdinalIgnoreCase);
            var tooLarge = isFat32 ? files.Where(f => f.Length > BackupEngine.Fat32MaxFileSize).ToList() : [];
            if (tooLarge.Count > 0)
                Notices.Add(new Notice(loc.Format("B_Fat32Warn", tooLarge.Count), false));

            var needed = files.Sum(f => f.Length) - tooLarge.Sum(f => f.Length);
            if (needed + BackupEngine.SpaceMargin > drive.FreeBytes)
            {
                Notices.Add(new Notice(loc.Format("B_SpaceWarn", PathUtil.FormatBytes(needed), PathUtil.FormatBytes(drive.FreeBytes)), true));
                blocking = true;
            }
        }

        CanStart = !blocking && !IsScanning && Folders.Count > 0 && SelectedDrive is not null;
        Raise(nameof(CanStart));
        Raise(nameof(HasFolders));
        Raise(nameof(HasProgramFiles));
        Raise(nameof(IsScanning));
        Raise(nameof(SummaryText));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task StartAsync()
    {
        if (SelectedDrive is null) return;
        var destination = SelectedDrive.Path;
        var options = new BackupOptions
        {
            Folders = Folders.Select(f => f.Path).ToList(),
            DestinationRoot = destination,
            Name = Name,
            ExportInstalledApps = ExportApps && WingetAvailable,
            ExportProgramList = ExportProgramList,
            ProgramListLabels = ProgramListText.Labels(),
            ExcludedFiles = Folders.SelectMany(f => f.Excluded).ToHashSet(StringComparer.OrdinalIgnoreCase),
        };
        var cached = Folders.Where(f => f.Scan is not null)
            .ToDictionary(f => f.Path, f => f.Scan!, StringComparer.OrdinalIgnoreCase);

        _cts = new CancellationTokenSource();
        Progress.Reset(Loc.Instance["P_Backup"]);
        State = PageState.Running;

        var engine = new BackupEngine(_knownFolders, new WingetService(), new RegistryInstalledProgramsSource());
        var progress = new Progress<CopyProgress>(Progress.Update);
        var token = _cts.Token;
        try
        {
            _result = await Task.Run(async () =>
            {
                var plan = await engine.PlanAsync(options, token, cached);
                return await engine.RunAsync(plan, progress, token);
            });
        }
        catch (OperationCanceledException)
        {
            State = PageState.Edit;
            return;
        }
        catch
        {
            State = PageState.Edit;
            throw;
        }

        WriteReadme(destination);
        if (!_result.Cancelled)
        {
            _settings.LastFolders = Folders.Select(f => f.Path).ToList();
            _settings.Save();
        }
        _selfCopy = CopySelf && CanCopySelf && !_result.Cancelled ? TryCopySelf(destination) : null;

        BuildResult();
        State = PageState.Done;
    }

    private void Cancel()
    {
        if (_cts is { IsCancellationRequested: false } && Dialogs.Confirm(Loc.Instance["P_ConfirmCancel"]))
            _cts.Cancel();
    }

    private static (bool Done, string? Error) TryCopySelf(string destinationRoot)
    {
        try
        {
            var dir = Path.Combine(destinationRoot, BackupEngine.AppFolderName);
            var target = Path.Combine(dir, "SafeRestorer.exe");
            var source = Environment.ProcessPath!;
            if (!PathUtil.IsSame(source, target))
            {
                Directory.CreateDirectory(dir);
                File.Copy(source, target, overwrite: true);
            }
            return (true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>A short note on the drive for anyone who finds it without the app.</summary>
    private static void WriteReadme(string destinationRoot)
    {
        try
        {
            var file = Path.Combine(destinationRoot, BackupEngine.AppFolderName, "README.txt");
            var text = new StringBuilder()
                .AppendLine("Safe Restorer")
                .AppendLine("=============")
                .AppendLine()
                .AppendLine("PL: Tu są kopie folderów zrobione przez Safe Restorer. Po formacie uruchom SafeRestorer.exe")
                .AppendLine("    i wybierz \"Wczytaj\". Pliki są w zwykłych folderach w backups\\<kopia>\\data.")
                .AppendLine()
                .AppendLine("EN: These are folder backups made by Safe Restorer. After reinstalling Windows run")
                .AppendLine("    SafeRestorer.exe and choose \"Restore\". Files are plain folders in backups\\<backup>\\data.")
                .AppendLine()
                .AppendLine(AppInfo.RepositoryUrl)
                .ToString();
            File.WriteAllText(file, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void BuildResult()
    {
        ResultLines.Clear();
        SkippedLines.Clear();
        if (_result is null) return;
        var loc = Loc.Instance;
        var manifest = _result.Manifest;

        if (_result.Cancelled) ResultLines.Add(loc["R_BackupCancelledText"]);
        ResultLines.Add(loc.Format("R_BackupSummary", manifest.TotalFiles, PathUtil.FormatBytes(manifest.TotalBytes), _result.BackupDirectory));
        if (_result.Winget is { } w)
            ResultLines.Add(w.Success ? loc.Format("R_WingetSaved", w.PackageCount) : loc.Format("R_WingetFailed", w.Message));
        if (_result.ProgramListCount is { } count)
            ResultLines.Add(loc.Format("R_ProgramListSaved", count));
        else if (_result.ProgramListError is { } error)
            ResultLines.Add(loc.Format("R_ProgramListFailed", error));
        if (_selfCopy is { } copy)
            ResultLines.Add(copy.Done ? loc["R_SelfCopied"] : loc.Format("R_SelfCopyFailed", copy.Error));
        if (!_result.Cancelled) ResultLines.Add(loc["R_Next"]);

        foreach (var line in Reasons.ToLines(manifest.Items.SelectMany(i =>
                     i.Skipped.Select(s => s with { Path = Path.Combine(i.DisplayName, s.Path) }))))
            SkippedLines.Add(line);

        Raise(nameof(ResultTitle));
        Raise(nameof(ResultSuccess));
        Raise(nameof(SkippedHeader));
        Raise(nameof(HasSkipped));
    }

    private void RefreshTexts()
    {
        foreach (var q in QuickFolders) q.RaiseAll();
        foreach (var f in Folders) f.RaiseAll();
        foreach (var d in Drives) d.RaiseAll();
        Revalidate();
        if (State == PageState.Done) BuildResult();
        RaiseAll();
    }
}
