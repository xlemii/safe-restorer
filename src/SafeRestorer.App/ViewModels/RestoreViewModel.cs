using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using SafeRestorer.App.Infrastructure;
using SafeRestorer.Core;

namespace SafeRestorer.App.ViewModels;

public sealed class BackupRowVm(BackupEntry entry) : ObservableObject
{
    public BackupEntry Entry { get; } = entry;
    public string Title => Entry.Manifest.Name;
    public bool IsIncomplete => !Entry.Manifest.Completed;

    public string Meta => Loc.Instance.Format("RS_BackupMeta",
        Entry.Manifest.CreatedAt.ToLocalTime().ToString("g", Loc.Instance.Culture),
        PathUtil.FormatBytes(Entry.Manifest.TotalBytes),
        Entry.Manifest.Items.Count,
        Entry.Manifest.ComputerName);

    public string Location => Entry.Directory;
}

public sealed class RestoreRowVm : ObservableObject
{
    private readonly Action? _changed;
    private bool _isSelected = true;
    private TargetStatus _status;
    private string? _targetPath;

    public RestoreRowVm(BackupItem item, ResolvedTarget target, string backupDirectory, Action changed)
    {
        Item = item;
        SourcePath = Path.Combine(backupDirectory, item.StoredPath);
        var source = SourcePath;
        Preview = new FilePreviewVm(source)
        {
            LazyScan = ct => FileScanner.Scan(source, ct),
            ExcludedNotice = Loc.Instance["RS_ExcludedInfo"],
        };
        Preview.SelectionChanged += () =>
        {
            Raise(nameof(SizeText));
            _changed?.Invoke();
        };
        _status = target.Status;
        _targetPath = target.TargetPath;
        _changed = changed;
        ChangeCommand = new RelayCommand(Change);
        ConfirmCommand = new RelayCommand(() => Status = TargetStatus.Manual);
    }

    public BackupItem Item { get; }

    /// <summary>The copy of this folder inside the backup.</summary>
    public string SourcePath { get; }

    /// <summary>Tree of the backed-up files; unticked files are not restored.</summary>
    public FilePreviewVm Preview { get; }

    /// <summary>Bytes that will be restored (all files until the preview was opened).</summary>
    public long SelectedBytes => Preview.Scan is null ? Item.TotalBytes : Preview.IncludedBytes;

    /// <summary>Unticked files as paths relative to the folder, for the restore engine.</summary>
    public IReadOnlySet<string> ExcludedRelativePaths =>
        Preview.Excluded.Select(f => Path.GetRelativePath(SourcePath, f)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public ICommand ChangeCommand { get; }
    public ICommand ConfirmCommand { get; }

    public bool IsSelected { get => _isSelected; set { if (Set(ref _isSelected, value)) _changed?.Invoke(); } }

    public TargetStatus Status
    {
        get => _status;
        private set
        {
            if (!Set(ref _status, value)) return;
            Raise(nameof(StatusText));
            Raise(nameof(CanConfirm));
            _changed?.Invoke();
        }
    }

    public string? TargetPath { get => _targetPath; private set { Set(ref _targetPath, value); Raise(nameof(TargetText)); } }

    public string Name => Item.DisplayName;
    public string Glyph => KnownFolderNames.Glyph(Item.KnownFolder is not null && Item.RelativePath.Length == 0 ? Item.KnownFolder : null);
    public string SizeText => Preview.Scan is null
        ? Loc.Instance.Format("B_FilesFmt", PathUtil.FormatBytes(Item.TotalBytes), Item.FileCount)
        : Loc.Instance.Format("B_FilesFmt", PathUtil.FormatBytes(Preview.IncludedBytes), Preview.IncludedCount)
          + (Preview.ExcludedCount > 0 ? " " + Loc.Instance.Format("B_ExcludedFmt", Preview.ExcludedCount) : "");
    public string WasText => Loc.Instance.Format("RS_WasAt", Item.OriginalPath);
    public string StatusText => Loc.Instance["RS_Status_" + Status];
    public string TargetText => TargetPath ?? Loc.Instance["RS_NoTarget"];
    public bool CanConfirm => Status == TargetStatus.Similar;

    private void Change()
    {
        var initial = TargetPath is null ? null : Path.GetDirectoryName(TargetPath);
        var picked = Dialogs.PickFolders(Loc.Instance.Format("Dlg_Target", Name), multiple: false, initial).FirstOrDefault();
        if (picked is null) return;

        // Picking "D:\Games" for "Portable" means D:\Games\Portable; picking "...\Portable" itself is used as is.
        var name = PathUtil.SafeName(Name);
        var normalized = PathUtil.Normalize(picked);
        TargetPath = string.Equals(Path.GetFileName(normalized), name, StringComparison.OrdinalIgnoreCase)
            ? normalized
            : Path.Combine(normalized, name);
        Status = TargetStatus.Manual;
        IsSelected = true;
        _changed?.Invoke();
    }

    /// <summary>Sets the target directly (used by "Restore all into one folder").</summary>
    internal void SetTarget(string path)
    {
        TargetPath = path;
        Status = TargetStatus.Manual;
    }
}

public sealed class ProgramRowVm(string id) : ObservableObject
{
    private bool _isSelected = true;
    public string Id { get; } = id;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

public sealed class RestoreViewModel : ObservableObject
{
    private BackupRowVm? _selectedBackup;
    private bool _isSearching;
    private bool _searched;
    private ConflictPolicy _policy = ConflictPolicy.KeepBoth;
    private bool _verify;
    private PageState _state = PageState.Edit;
    private CancellationTokenSource? _cts;
    private RestoreResult? _result;

    public RestoreViewModel()
    {
        SearchCommand = new AsyncCommand(SearchAsync);
        PickFolderCommand = new RelayCommand(PickFolder);
        StartCommand = new AsyncCommand(StartAsync, () => BlockReason is null);
        CancelCommand = new RelayCommand(Cancel);
        BackCommand = new RelayCommand(() => State = PageState.Edit);
        RestartAdminCommand = new RelayCommand(() => AppInfo.RestartAsAdmin());
        OpenPathCommand = new RelayCommand(p => { if (p is string path && Directory.Exists(path)) Dialogs.OpenInExplorer(path); });
        SelectAllProgramsCommand = new RelayCommand(() => { foreach (var p in Programs) p.IsSelected = true; });
        SelectNoProgramsCommand = new RelayCommand(() => { foreach (var p in Programs) p.IsSelected = false; });
        InstallProgramsCommand = new RelayCommand(InstallPrograms, () => Programs.Any(p => p.IsSelected));
        OpenProgramListCommand = new RelayCommand(OpenProgramList, () => ProgramListPath is not null);
        AllIntoOneFolderCommand = new RelayCommand(() =>
        {
            var picked = Dialogs.PickFolders(Loc.Instance["Dlg_OneFolder"], multiple: false).FirstOrDefault();
            if (picked is not null) RestoreAllInto(picked);
        }, () => Items.Any(i => i.IsSelected));
        OpenBookmarksCommand = new RelayCommand(() =>
        {
            if (SelectedBackup is { } b) Dialogs.OpenInExplorer(Path.Combine(b.Entry.Directory, BrowserBookmarks.FolderName));
        });
    }

    public ObservableCollection<BackupRowVm> Backups { get; } = [];
    public ObservableCollection<RestoreRowVm> Items { get; } = [];
    public ObservableCollection<ProgramRowVm> Programs { get; } = [];
    public ProgressVm Progress { get; } = new();

    public ICommand SearchCommand { get; }
    public ICommand PickFolderCommand { get; }
    public ICommand StartCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand RestartAdminCommand { get; }
    public ICommand OpenPathCommand { get; }
    public ICommand SelectAllProgramsCommand { get; }
    public ICommand SelectNoProgramsCommand { get; }
    public ICommand InstallProgramsCommand { get; }
    public ICommand OpenProgramListCommand { get; }
    public ICommand OpenBookmarksCommand { get; }
    public ICommand AllIntoOneFolderCommand { get; }

    /// <summary>
    /// Points every ticked folder to a subfolder of <paramref name="folder"/> (e.g. D:\From backup\Photos),
    /// handy on another computer or to check a backup without touching the original places.
    /// </summary>
    public void RestoreAllInto(string folder)
    {
        var root = PathUtil.Normalize(folder);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Items.Where(i => i.IsSelected))
        {
            var name = PathUtil.SafeName(row.Name);
            var candidate = name;
            for (var n = 2; !used.Add(candidate); n++) candidate = $"{name} ({n})";
            row.SetTarget(Path.Combine(root, candidate));
        }
        OnRowsChanged();
    }

    public bool IsSearching { get => _isSearching; private set { Set(ref _isSearching, value); Raise(nameof(ShowNoBackups)); } }
    public bool ShowNoBackups => _searched && !IsSearching && Backups.Count == 0;
    public bool HasBackup => SelectedBackup is not null;
    public bool HasPrograms => Programs.Count > 0;

    /// <summary>Full path of the Notepad program list in the selected backup, if it has one.</summary>
    public string? ProgramListPath => SelectedBackup?.Entry.Manifest.ProgramListFile is { } file
        && File.Exists(Path.Combine(SelectedBackup.Entry.Directory, file))
            ? Path.Combine(SelectedBackup.Entry.Directory, file)
            : null;

    public bool HasProgramList => ProgramListPath is not null;

    public bool HasBookmarks => SelectedBackup?.Entry.Manifest.BookmarkFiles.Count > 0;
    public string BookmarksHelp => SelectedBackup is { } b
        ? Loc.Instance.Format("RS_BookmarksHelp", b.Entry.Manifest.BookmarkFiles.Count, b.Entry.Manifest.BookmarkCount)
        : "";
    public string ProgramListHelp => Loc.Instance.Format("RS_ProgramListHelp", SelectedBackup?.Entry.Manifest.ProgramListCount ?? 0);
    public string ProgramsHeader => Loc.Instance.Format("RS_Programs", Programs.Count);

    public BackupRowVm? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (!Set(ref _selectedBackup, value)) return;
            LoadBackup();
            Raise(nameof(HasBackup));
        }
    }

    /// <summary>Read every restored file back and compare SHA-256 checksums.</summary>
    public bool Verify { get => _verify; set => Set(ref _verify, value); }

    public bool IsKeepBoth { get => _policy == ConflictPolicy.KeepBoth; set { if (value) SetPolicy(ConflictPolicy.KeepBoth); } }
    public bool IsOverwrite { get => _policy == ConflictPolicy.Overwrite; set { if (value) SetPolicy(ConflictPolicy.Overwrite); } }
    public bool IsSkipExisting { get => _policy == ConflictPolicy.SkipExisting; set { if (value) SetPolicy(ConflictPolicy.SkipExisting); } }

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

    /// <summary>"Not enough space on C:\ …" when a target drive looks too small (a warning, not a blocker:
    /// identical files are skipped, so the restore may still fit).</summary>
    public string? SpaceWarning
    {
        get
        {
            var shortages = SpaceCheck.FindShortages(
                Items.Where(i => i.IsSelected && i.TargetPath is not null).Select(i => (i.TargetPath!, i.SelectedBytes)),
                SpaceCheck.FreeBytes);
            return shortages.Count == 0
                ? null
                : string.Join("\n", shortages.Select(s => Loc.Instance.Format("RS_SpaceWarn", s.Drive,
                    PathUtil.FormatBytes(s.NeededBytes), PathUtil.FormatBytes(s.FreeBytes))));
        }
    }

    public string? BlockReason
    {
        get
        {
            var selected = Items.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0) return Loc.Instance["RS_BlockedNone"];
            if (selected.Any(i => i.Status == TargetStatus.NeedsChoice)) return Loc.Instance["RS_BlockedChoice"];
            if (selected.Any(i => i.Status == TargetStatus.Similar)) return Loc.Instance["RS_BlockedSimilar"];
            return null;
        }
    }

    public string SummaryText
    {
        get
        {
            var selected = Items.Where(i => i.IsSelected).ToList();
            return Loc.Instance.Format("RS_Summary", PathUtil.FormatBytes(selected.Sum(i => i.SelectedBytes)), selected.Count);
        }
    }

    // Result
    public string ResultTitle => _result is null ? ""
        : Loc.Instance[_result.DriveLost ? "R_DriveLost" : _result.Cancelled ? "R_RestoreCancelled" : "R_RestoreDone"];
    public bool ResultSuccess => _result is { Cancelled: false, DriveLost: false } r && r.Errors.Count == 0;
    public string ResultStats => _result is null ? "" :
        (_result.DriveLost ? Loc.Instance["R_DriveLostRestoreText"] + "\n\n" : "") +
        Loc.Instance.Format("R_RestoreStats",
            _result.Copied, _result.Identical, _result.Renamed, _result.Overwritten, _result.SkippedExisting);
    public bool NeedsAdmin => _result?.AccessDenied == true;
    public ObservableCollection<ResultLine> RestoredTargets { get; } = [];
    public ObservableCollection<ResultLine> ErrorLines { get; } = [];
    public string ErrorsHeader => Loc.Instance.Format("R_ErrorsHeader", _result?.Errors.Count ?? 0);
    public bool HasErrors => ErrorLines.Count > 0;

    /// <summary>Runs the first search once, when the page is shown.</summary>
    public void EnsureSearched()
    {
        if (!_searched && !IsSearching) SearchCommand.Execute(null);
    }

    private async Task SearchAsync()
    {
        IsSearching = true;
        try
        {
            var found = await Task.Run(BackupLocator.FindOnAllDrives);
            var previous = SelectedBackup?.Entry.Directory;
            Backups.Clear();
            foreach (var entry in found) Backups.Add(new BackupRowVm(entry));
            SelectedBackup = Backups.FirstOrDefault(b => previous is not null && PathUtil.IsSame(b.Entry.Directory, previous))
                             ?? Backups.FirstOrDefault();
        }
        finally
        {
            _searched = true;
            IsSearching = false;
        }
    }

    private void PickFolder()
    {
        var picked = Dialogs.PickFolders(Loc.Instance["Dlg_BackupSource"], multiple: false).FirstOrDefault();
        if (picked is not null) OpenLocation(picked);
    }

    public void OpenLocation(string path)
    {
        var found = BackupLocator.Find(path);
        _searched = true;
        if (found.Count == 0)
        {
            Dialogs.Info(Loc.Instance["RS_NoBackups"]);
            return;
        }

        foreach (var entry in found)
        {
            if (Backups.All(b => !PathUtil.IsSame(b.Entry.Directory, entry.Directory)))
                Backups.Insert(0, new BackupRowVm(entry));
        }
        SelectedBackup = Backups.First(b => PathUtil.IsSame(b.Entry.Directory, found[0].Directory));
        Raise(nameof(ShowNoBackups));
    }

    private void LoadBackup()
    {
        Items.Clear();
        Programs.Clear();
        if (SelectedBackup is { } backup)
        {
            // Never suggest the drive the backup sits on as a restore target.
            var resolver = new PathResolver(new WindowsKnownFolderProvider(), new RealFileSystemProbe(),
                Path.GetPathRoot(backup.Entry.Directory));
            foreach (var item in backup.Entry.Manifest.Items)
                Items.Add(new RestoreRowVm(item, resolver.Resolve(item), backup.Entry.Directory, OnRowsChanged));

            if (backup.Entry.Manifest.InstalledAppsFile is { } appsFile)
            {
                foreach (var package in WingetService.ReadPackages(Path.Combine(backup.Entry.Directory, appsFile)))
                    Programs.Add(new ProgramRowVm(package.Id));
            }
        }

        Raise(nameof(HasPrograms));
        Raise(nameof(ProgramsHeader));
        Raise(nameof(HasProgramList));
        Raise(nameof(ProgramListHelp));
        Raise(nameof(HasBookmarks));
        Raise(nameof(BookmarksHelp));
        OnRowsChanged();
    }

    private void OnRowsChanged()
    {
        Raise(nameof(BlockReason));
        Raise(nameof(SpaceWarning));
        Raise(nameof(SummaryText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void SetPolicy(ConflictPolicy policy)
    {
        _policy = policy;
        Raise(nameof(IsKeepBoth));
        Raise(nameof(IsOverwrite));
        Raise(nameof(IsSkipExisting));
    }

    private void OpenProgramList()
    {
        if (ProgramListPath is not { } path) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe")
            {
                ArgumentList = { path },
                UseShellExecute = true,
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Dialogs.OpenInExplorer(Path.GetDirectoryName(path)!);
        }
    }

    private void InstallPrograms()
    {
        if (SelectedBackup?.Entry.Manifest.InstalledAppsFile is not { } appsFile) return;
        if (!WingetService.IsAvailable())
        {
            Dialogs.Info(Loc.Instance["RS_WingetMissing"]);
            return;
        }

        var source = Path.Combine(SelectedBackup.Entry.Directory, appsFile);
        var import = Path.Combine(Path.GetTempPath(), "SafeRestorer-winget-import.json");
        WingetService.WriteFiltered(source, Programs.Where(p => p.IsSelected).Select(p => p.Id), import);
        if (!WingetService.LaunchImport(import)) Dialogs.Info(Loc.Instance["RS_WingetMissing"]);
    }

    private async Task StartAsync()
    {
        if (SelectedBackup is null || BlockReason is not null) return;
        if (_policy == ConflictPolicy.Overwrite && !Dialogs.Confirm(Loc.Instance["RS_ConfirmOverwrite"])) return;
        if (SpaceWarning is { } space && !Dialogs.Confirm(space + "\n\n" + Loc.Instance["RS_SpaceConfirm"])) return;

        var backupDir = SelectedBackup.Entry.Directory;
        var jobs = Items.Where(i => i.IsSelected && i.TargetPath is not null)
            .Select(i => new RestoreJob(i.Item, i.TargetPath!, i.ExcludedRelativePaths))
            .ToList();
        var policy = _policy;
        var verify = Verify;
        var suffix = Loc.Instance["RS_ConflictSuffix"];

        _cts = new CancellationTokenSource();
        Progress.Reset(Loc.Instance["P_Restore"]);
        State = PageState.Running;
        using var keepAwake = SleepBlocker.Begin(); // no sleep while copying
        using var taskbar = TaskbarProgress.Begin();
        var progress = new Progress<CopyProgress>(Progress.Update);
        var token = _cts.Token;

        try
        {
            _result = await Task.Run(() => new RestoreEngine().RunAsync(backupDir, jobs, policy, suffix, progress, token, verify));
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

        RestoredTargets.Clear();
        foreach (var job in jobs) RestoredTargets.Add(new ResultLine(job.Item.DisplayName, job.TargetPath));
        BuildResult();
        State = PageState.Done;
    }

    private void Cancel()
    {
        if (_cts is { IsCancellationRequested: false } && Dialogs.Confirm(Loc.Instance["P_ConfirmCancel"]))
            _cts.Cancel();
    }

    private void BuildResult()
    {
        ErrorLines.Clear();
        if (_result is not null)
            foreach (var e in _result.Errors.Take(500)) ErrorLines.Add(new ResultLine(e.Path, Reasons.Localize(e.Reason)));
        Raise(nameof(ResultTitle));
        Raise(nameof(ResultSuccess));
        Raise(nameof(ResultStats));
        Raise(nameof(NeedsAdmin));
        Raise(nameof(ErrorsHeader));
        Raise(nameof(HasErrors));
    }
}
