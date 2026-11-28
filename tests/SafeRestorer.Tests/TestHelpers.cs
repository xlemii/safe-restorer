using SafeRestorer.Core;

namespace SafeRestorer.Tests;

/// <summary>Known folders that point wherever a test wants (simulates another user name / fresh install).</summary>
internal sealed class FakeKnownFolders(Dictionary<KnownFolderId, string> paths) : IKnownFolderProvider
{
    public string? GetPath(KnownFolderId id) => paths.TryGetValue(id, out var p) ? PathUtil.Normalize(p) : null;
}

internal sealed class FakeFileSystem(IEnumerable<string> fixedRoots, IEnumerable<string> existingDirs) : IFileSystemProbe
{
    private readonly HashSet<string> _dirs = new(existingDirs.Select(PathUtil.Normalize), StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _roots = fixedRoots.ToList();

    public bool DirectoryExists(string path) => _dirs.Contains(PathUtil.Normalize(path));
    public IReadOnlyList<string> GetFixedDriveRoots() => _roots;
}

/// <summary>A temporary folder deleted after the test.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sr-test-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string Sub(params string[] parts)
    {
        var p = System.IO.Path.Combine([Path, .. parts]);
        Directory.CreateDirectory(p);
        return p;
    }

    public static string WriteFile(string path, string content, DateTime? lastWriteUtc = null)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (lastWriteUtc is { } t) File.SetLastWriteTimeUtc(path, t);
        return path;
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
