namespace SafeRestorer.Core;

/// <summary>A folder in the preview tree built from a flat list of scanned files.</summary>
public sealed class FileTreeNode
{
    public string Name { get; init; } = "";

    /// <summary>Path relative to the scanned root; empty for the root itself.</summary>
    public string RelativePath { get; init; } = "";

    /// <summary>0 for folders directly inside the root, -1 for the root.</summary>
    public int Depth { get; init; }

    public List<FileTreeNode> Folders { get; } = [];

    /// <summary>Files directly in this folder.</summary>
    public List<ScannedFile> Files { get; } = [];

    /// <summary>Files in this folder and every subfolder.</summary>
    public List<ScannedFile> AllFiles { get; } = [];

    public long TotalBytes { get; private set; }

    /// <summary>Builds the folder tree; folders and files are sorted by name.</summary>
    public static FileTreeNode Build(IEnumerable<ScannedFile> files)
    {
        var root = new FileTreeNode { Depth = -1 };
        var index = new Dictionary<string, FileTreeNode>(StringComparer.OrdinalIgnoreCase) { [""] = root };

        foreach (var file in files)
        {
            var dir = Path.GetDirectoryName(file.RelativePath) ?? "";
            GetOrCreate(dir, index).Files.Add(file);
        }

        root.Finish();
        return root;
    }

    private static FileTreeNode GetOrCreate(string relativeDir, Dictionary<string, FileTreeNode> index)
    {
        if (index.TryGetValue(relativeDir, out var existing)) return existing;
        var parentDir = Path.GetDirectoryName(relativeDir) ?? "";
        var parent = GetOrCreate(parentDir, index);
        var node = new FileTreeNode
        {
            Name = Path.GetFileName(relativeDir),
            RelativePath = relativeDir,
            Depth = parent.Depth + 1,
        };
        parent.Folders.Add(node);
        index[relativeDir] = node;
        return node;
    }

    /// <summary>Sorts children and fills <see cref="AllFiles"/> and <see cref="TotalBytes"/> bottom-up.</summary>
    private void Finish()
    {
        Folders.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        Files.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        foreach (var folder in Folders)
        {
            folder.Finish();
            AllFiles.AddRange(folder.AllFiles);
        }
        AllFiles.AddRange(Files);
        TotalBytes = AllFiles.Sum(f => f.Length);
    }
}
