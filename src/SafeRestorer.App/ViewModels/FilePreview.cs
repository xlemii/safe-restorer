using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SafeRestorer.App.Infrastructure;
using SafeRestorer.Core;

namespace SafeRestorer.App.ViewModels;

/// <summary>
/// Preview of the files inside one folder: a folder tree with tick boxes, format summary and thumbnails.
/// Used on the backup page (source folders) and on the restore page (folders inside a backup).
/// The tree is built in the background so huge folders never freeze the window.
/// </summary>
public sealed class FilePreviewVm : ObservableObject
{
    public const int MaxFilesPerFolder = 1000;
    public const int LargestCount = 200;

    private readonly Dictionary<ScannedFile, FileRowVm> _fileRows = [];

    // Incremental tick counting: which folder holds each file, and which folders changed in this batch.
    private readonly Dictionary<ScannedFile, FolderNodeVm> _folderOf = [];
    private readonly HashSet<FolderNodeVm> _touched = [];
    private ScanResult? _scan;
    private bool _showFiles;
    private bool _isLoading;
    private FolderNodeVm? _tree;
    private string _formatSummary = "";
    private int _version;
    private bool _skipJunk;
    private bool _showLargest;

    public FilePreviewVm(string rootPath)
    {
        RootPath = rootPath;
        OpenFileCommand = new RelayCommand(p => { if (p is FileRowVm f) Dialogs.OpenFile(f.FullPath); });
        ToggleFolderCommand = new RelayCommand(p => { if (p is FolderNodeVm f) f.IsExpanded = !f.IsExpanded; });
        IncludeAllCommand = new RelayCommand(IncludeAll);
    }

    /// <summary>Folder the relative paths are based on.</summary>
    public string RootPath { get; }

    /// <summary>Text shown when some files are unticked (differs between backup and restore).</summary>
    public string ExcludedNotice { get; init; } = Loc.Instance["B_ExcludedInfo"];

    /// <summary>Optional: how to scan the folder when the preview is opened and no scan exists yet.</summary>
    public Func<CancellationToken, ScanResult>? LazyScan { get; init; }

    public ICommand OpenFileCommand { get; }
    public ICommand ToggleFolderCommand { get; }
    public ICommand IncludeAllCommand { get; }

    /// <summary>Raised when files are ticked or unticked (sizes and checks must be recalculated).</summary>
    public event Action? SelectionChanged;

    public ScanResult? Scan
    {
        get => _scan;
        set
        {
            Set(ref _scan, value);
            Reset();
            Raise(nameof(HasNoFiles));
        }
    }

    public bool ShowFiles
    {
        get => _showFiles;
        set
        {
            if (!Set(ref _showFiles, value)) return;
            Raise(nameof(HasNoFiles));
            if (value && _tree is null) _ = BuildAsync();
        }
    }

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }

    /// <summary>Hide junk (node_modules, Thumbs.db, temp files…): it is not shown and not counted.</summary>
    public bool SkipJunk
    {
        get => _skipJunk;
        set
        {
            if (!Set(ref _skipJunk, value)) return;
            Rebuild();
            RaiseSelection(notify: true);
        }
    }

    /// <summary>Flat list of the biggest files instead of the folder tree.</summary>
    public bool ShowLargest
    {
        get => _showLargest;
        set { if (Set(ref _showLargest, value)) RefreshRows(); }
    }

    public int JunkCount => SkipJunk && Scan is not null ? Scan.Files.Count(f => JunkFilter.IsJunk(f.RelativePath)) : 0;

    /// <summary>
    /// Visible rows, in order: subfolders (<see cref="FolderNodeVm"/>), files (<see cref="FileRowVm"/>) and
    /// "more files" notes (<see cref="MoreRowVm"/>). Expanding or collapsing a folder inserts or removes rows.
    /// </summary>
    public ObservableCollection<object> Nodes { get; } = [];

    /// <summary>The whole folder tree (the root itself is not shown); null until built.</summary>
    public FolderNodeVm? Tree => _tree;

    /// <summary>Full paths of unticked files; they are left out.</summary>
    public HashSet<string> Excluded { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<ScannedFile> AllFiles =>
        Scan is null ? [] : SkipJunk ? Scan.Files.Where(f => !JunkFilter.IsJunk(f.RelativePath)) : Scan.Files;
    public IEnumerable<ScannedFile> IncludedFiles => AllFiles.Where(f => !Excluded.Contains(f.FullPath));
    public long IncludedBytes => IncludedFiles.Sum(f => f.Length);
    public int IncludedCount => IncludedFiles.Count();
    public int ExcludedCount => Excluded.Count;
    public bool HasExcluded => Excluded.Count > 0;
    public bool HasNoFiles => ShowFiles && Scan is { Files.Count: 0 };

    /// <summary>"JPG 120 · PNG 30 · MP4 4 · other 7" (computed in the background together with the tree).</summary>
    public string FormatSummary { get => _formatSummary; private set => Set(ref _formatSummary, value); }

    private void Reset()
    {
        Excluded.Clear();
        Rebuild();
        RaiseSelection(notify: false);
    }

    /// <summary>Drops the built tree (keeps the ticks) and rebuilds it if the preview is open.</summary>
    private void Rebuild()
    {
        _version++;
        _tree = null;
        _fileRows.Clear();
        Nodes.Clear();
        FormatSummary = "";
        IsLoading = false;
        Raise(nameof(Tree));
        Raise(nameof(JunkCount));
        if (ShowFiles && Scan is not null) _ = BuildAsync();
    }

    /// <summary>Scans (if needed) and builds the tree and the format summary off the UI thread.</summary>
    private async Task BuildAsync()
    {
        var version = ++_version;
        IsLoading = true;
        try
        {
            if (Scan is null && LazyScan is { } scan)
            {
                var result = await Task.Run(() => scan(CancellationToken.None));
                if (version != _version) return;
                _scan = result;
                Raise(nameof(Scan));
                Raise(nameof(HasNoFiles));
                RaiseSelection(notify: true);
            }

            if (Scan is null) return;
            var files = AllFiles.ToList();
            var (node, summary) = await Task.Run(() => (FileTreeNode.Build(files), BuildFormatSummary(files)));
            if (version != _version) return; // the scan changed meanwhile

            _tree = new FolderNodeVm(node, this, parent: null);
            _folderOf.Clear();
            _tree.MapFiles(_folderOf);
            _tree.Recalculate(Excluded);
            FormatSummary = summary;
            Raise(nameof(Tree));
            RefreshRows();
        }
        finally
        {
            if (version == _version) IsLoading = false;
        }
    }

    private static string BuildFormatSummary(IReadOnlyCollection<ScannedFile> files)
    {
        if (files.Count == 0) return "";
        var groups = files
            .GroupBy(f => FileRowVm.FormatOf(f.RelativePath))
            .OrderByDescending(g => g.Count())
            .ToList();
        var parts = groups.Take(8).Select(g => $"{g.Key} {g.Count():N0}").ToList();
        var rest = groups.Skip(8).Sum(g => g.Count());
        if (rest > 0) parts.Add($"{Loc.Instance["B_FormatsOther"]} {rest:N0}");
        return string.Join("  ·  ", parts);
    }

    /// <summary>Rows shown below a folder: its subfolders (and their rows, when expanded), then its files.</summary>
    private List<object> RowsUnder(FolderNodeVm folder)
    {
        var rows = new List<object>();
        foreach (var child in folder.Children)
        {
            rows.Add(child);
            if (child.IsExpanded) rows.AddRange(RowsUnder(child));
        }

        var files = folder.Node.Files;
        var depth = folder.Depth + 1;
        foreach (var file in files.Take(MaxFilesPerFolder))
            rows.Add(RowFor(file, depth));
        if (files.Count > MaxFilesPerFolder)
            rows.Add(new MoreRowVm(Loc.Instance.Format("B_FilesMore", MaxFilesPerFolder, files.Count), depth));
        return rows;
    }

    private FileRowVm RowFor(ScannedFile file, int depth, bool showPath = false)
    {
        if (!_fileRows.TryGetValue(file, out var row))
            _fileRows[file] = row = new FileRowVm(file, !Excluded.Contains(file.FullPath), OnFileToggled);
        row.Depth = depth;
        row.ShowPath = showPath;
        return row;
    }

    /// <summary>Fills the visible rows for the current view: the folder tree or the biggest files.</summary>
    private void RefreshRows()
    {
        Nodes.Clear();
        if (ShowLargest)
        {
            foreach (var file in AllFiles.OrderByDescending(f => f.Length).Take(LargestCount))
                Nodes.Add(RowFor(file, 0, showPath: true));
        }
        else if (_tree is not null)
        {
            foreach (var row in RowsUnder(_tree)) Nodes.Add(row);
        }
    }

    internal void OnFolderExpandedChanged(FolderNodeVm folder)
    {
        var index = Nodes.IndexOf(folder);
        if (index < 0) return;

        if (folder.IsExpanded)
        {
            var rows = RowsUnder(folder);
            for (var i = 0; i < rows.Count; i++) Nodes.Insert(index + 1 + i, rows[i]);
        }
        else
        {
            // Remove every following row that is deeper than the folder (its descendants).
            while (index + 1 < Nodes.Count && DepthOf(Nodes[index + 1]) > folder.Depth)
                Nodes.RemoveAt(index + 1);
        }
    }

    private static int DepthOf(object row) => row switch
    {
        FolderNodeVm f => f.Depth,
        FileRowVm f => f.Depth,
        MoreRowVm m => m.Depth,
        _ => 0,
    };

    internal void SetFolderIncluded(FolderNodeVm folder, bool include)
    {
        foreach (var file in folder.Node.AllFiles) SetIncluded(file, include);
        RaiseSelection(notify: true);
    }

    /// <summary>Updates the unticked counters of the file's folder and all its parents (no full recount).</summary>
    private void CountChange(ScannedFile file, int delta)
    {
        if (!_folderOf.TryGetValue(file, out var folder)) return;
        for (var node = folder; node is not null; node = node.Parent)
        {
            node.AddExcluded(delta);
            _touched.Add(node);
        }
    }

    /// <summary>Unticks the given files (full paths) that exist in the current scan.</summary>
    public void ExcludePaths(IEnumerable<string> fullPaths)
    {
        if (Scan is null) return;
        var wanted = new HashSet<string>(fullPaths, StringComparer.OrdinalIgnoreCase);
        foreach (var file in Scan.Files.Where(f => wanted.Contains(f.FullPath))) SetIncluded(file, false);
        RaiseSelection(notify: true);
    }

    public void IncludeAll()
    {
        Excluded.Clear();
        foreach (var row in _fileRows.Values) row.SetIncludedSilently(true);
        _tree?.Recalculate(Excluded);
        RaiseSelection(notify: true);
    }

    private void SetIncluded(ScannedFile file, bool include)
    {
        var changed = include ? Excluded.Remove(file.FullPath) : Excluded.Add(file.FullPath);
        if (changed) CountChange(file, include ? -1 : 1);
        if (_fileRows.TryGetValue(file, out var row)) row.SetIncludedSilently(include);
    }

    private void OnFileToggled(FileRowVm file)
    {
        var changed = file.IsIncluded ? Excluded.Remove(file.FullPath) : Excluded.Add(file.FullPath);
        if (changed) CountChange(file.File, file.IsIncluded ? -1 : 1);
        RaiseSelection(notify: true);
    }

    private void RaiseSelection(bool notify)
    {
        foreach (var node in _touched) node.RaiseCounts();
        _touched.Clear();
        Raise(nameof(ExcludedCount));
        Raise(nameof(HasExcluded));
        Raise(nameof(IncludedBytes));
        Raise(nameof(IncludedCount));
        Raise(nameof(JunkCount));
        if (notify) SelectionChanged?.Invoke();
    }
}

/// <summary>A subfolder row in the preview tree; can be expanded and ticked/unticked as a whole.</summary>
public sealed class FolderNodeVm : ObservableObject
{
    private readonly FilePreviewVm _owner;
    private bool _isExpanded;
    private int _excludedCount;

    public FolderNodeVm(FileTreeNode node, FilePreviewVm owner, FolderNodeVm? parent)
    {
        Node = node;
        _owner = owner;
        Parent = parent;
        Children = node.Folders.Select(f => new FolderNodeVm(f, owner, this)).ToList();
    }

    public FileTreeNode Node { get; }
    public FolderNodeVm? Parent { get; }
    public IReadOnlyList<FolderNodeVm> Children { get; }
    public string Name => Node.Name;
    public string FullPath => System.IO.Path.Combine(_owner.RootPath, Node.RelativePath);
    public int Depth => Node.Depth;
    public Thickness Indent => new(Math.Max(Depth, 0) * 22, 0, 0, 0);

    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (Set(ref _isExpanded, value)) _owner.OnFolderExpandedChanged(this); }
    }

    /// <summary>true = every file is ticked, false = none, null = some.</summary>
    public bool? IsIncluded
    {
        get => _excludedCount == 0 ? true : _excludedCount >= Node.AllFiles.Count ? false : null;
        set => _owner.SetFolderIncluded(this, value != false);
    }

    public string SummaryText =>
        Loc.Instance.Format(Node.AllFiles.Count == 1 ? "B_FolderSummaryOne" : "B_FolderSummary",
            Node.AllFiles.Count, PathUtil.FormatBytes(Node.TotalBytes)) +
        (_excludedCount > 0 ? " " + Loc.Instance.Format("B_ExcludedFmt", _excludedCount) : "");

    internal void MapFiles(Dictionary<ScannedFile, FolderNodeVm> map)
    {
        foreach (var file in Node.Files) map[file] = this;
        foreach (var child in Children) child.MapFiles(map);
    }

    internal void AddExcluded(int delta) => _excludedCount = Math.Max(0, _excludedCount + delta);

    internal void RaiseCounts()
    {
        Raise(nameof(IsIncluded));
        Raise(nameof(SummaryText));
    }

    /// <summary>Full recount (after building the tree or "Tick all"); single ticks use the incremental path.</summary>
    internal void Recalculate(HashSet<string> excluded)
    {
        foreach (var child in Children) child.Recalculate(excluded);
        var count = excluded.Count == 0 ? 0 : Node.AllFiles.Count(f => excluded.Contains(f.FullPath));
        if (count == _excludedCount) return;
        _excludedCount = count;
        Raise(nameof(IsIncluded));
        Raise(nameof(SummaryText));
    }
}

/// <summary>"Showing the first 1000 of 5000 files" note inside a big folder.</summary>
public sealed record MoreRowVm(string Text, int Depth)
{
    public Thickness Indent => new(Math.Max(Depth, 0) * 22, 0, 0, 0);
}

/// <summary>One file in the preview: name, format, size, thumbnail for images.</summary>
public sealed class FileRowVm(ScannedFile file, bool included, Action<FileRowVm> toggled) : ObservableObject
{
    private bool _isIncluded = included;
    private int _depth;

    public ScannedFile File { get; } = file;

    public int Depth
    {
        get => _depth;
        set { if (Set(ref _depth, value)) Raise(nameof(Indent)); }
    }

    public Thickness Indent => new(Math.Max(Depth, 0) * 22, 0, 0, 0);

    /// <summary>Ticked = included.</summary>
    public bool IsIncluded
    {
        get => _isIncluded;
        set { if (Set(ref _isIncluded, value)) toggled(this); }
    }

    internal void SetIncludedSilently(bool value)
    {
        if (_isIncluded == value) return;
        _isIncluded = value;
        Raise(nameof(IsIncluded));
    }

    public string FullPath => File.FullPath;
    public string Name => System.IO.Path.GetFileName(File.RelativePath);

    /// <summary>In the "largest files" list the subfolder is shown too.</summary>
    public bool ShowPath
    {
        get => _showPath;
        set { if (Set(ref _showPath, value)) Raise(nameof(DisplayName)); }
    }

    private bool _showPath;
    public string DisplayName => ShowPath ? File.RelativePath : Name;
    public string RelativePath => File.RelativePath;
    public string Format => FormatOf(File.RelativePath);
    public string SizeText => PathUtil.FormatBytes(File.Length);

    /// <summary>Upper-case extension without the dot ("JPG"), or "(none)".</summary>
    public static string FormatOf(string path)
    {
        var ext = System.IO.Path.GetExtension(path);
        return ext.Length > 1 ? ext[1..].ToUpperInvariant() : Loc.Instance["B_NoExt"];
    }

    // ---- Image previews (loaded in the background the first time the row or tooltip is shown) ----
    public const int ThumbnailSide = 56;   // shown at 28 px, sharp on 200 % screens
    public const int LargePreviewSide = 480;
    private ImagePreview? _thumbnail;
    private ImagePreview? _large;
    private bool _thumbnailRequested;
    private bool _largeRequested;

    public bool IsImage => ImageThumbnails.IsImage(File.FullPath, File.Length);

    /// <summary>Small preview for the row; null until loaded (or when the file is not a readable image).</summary>
    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbnailRequested && IsImage)
            {
                _thumbnailRequested = true;
                _ = LoadThumbnailAsync();
            }
            return _thumbnail?.Image;
        }
    }

    public bool HasThumbnail => _thumbnail is not null;

    /// <summary>Bigger preview for the tooltip; loaded only when the tooltip opens.</summary>
    public ImageSource? LargePreview
    {
        get
        {
            if (!_largeRequested && IsImage)
            {
                _largeRequested = true;
                _ = LoadLargeAsync();
            }
            return _large?.Image;
        }
    }

    /// <summary>"1920 × 1080 · 2.9 MB" (size only until the image is read).</summary>
    public string PreviewInfo
    {
        get
        {
            var dims = _large ?? _thumbnail;
            return dims is null ? SizeText : $"{dims.PixelWidth:N0} × {dims.PixelHeight:N0} · {SizeText}";
        }
    }

    private async Task LoadThumbnailAsync()
    {
        _thumbnail = await ImageThumbnails.LoadAsync(File.FullPath, ThumbnailSide);
        Raise(nameof(Thumbnail));
        Raise(nameof(HasThumbnail));
        Raise(nameof(PreviewInfo));
    }

    private async Task LoadLargeAsync()
    {
        _large = await ImageThumbnails.LoadAsync(File.FullPath, LargePreviewSide);
        Raise(nameof(LargePreview));
        Raise(nameof(PreviewInfo));
    }
}
