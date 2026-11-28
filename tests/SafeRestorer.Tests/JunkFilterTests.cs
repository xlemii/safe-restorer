using SafeRestorer.Core;

namespace SafeRestorer.Tests;

public class JunkFilterTests
{
    [Theory]
    [InlineData(@"app\node_modules\react\index.js", true)]
    [InlineData(@"tools\__pycache__\x.pyc", true)]
    [InlineData(@"Photos\Thumbs.db", true)]
    [InlineData(@"desktop.ini", true)]
    [InlineData(@"Docs\~$report.docx", true)]
    [InlineData(@"Downloads\movie.mp4.crdownload", true)]
    [InlineData(@"cache\a.TMP", true)]
    [InlineData(@"app\.git\HEAD", false)]          // repository history is user data
    [InlineData(@"app\bin\tool.exe", false)]
    [InlineData(@"Docs\report.docx", false)]
    [InlineData(@"my_node_modules_notes.txt", false)]
    public void Recognises_junk(string path, bool expected) => Assert.Equal(expected, JunkFilter.IsJunk(path));

    [Fact]
    public async Task Backup_skips_junk_when_asked()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        TempDir.WriteFile(Path.Combine(src, "keep.txt"), "keep");
        TempDir.WriteFile(Path.Combine(src, "Thumbs.db"), "x");
        TempDir.WriteFile(Path.Combine(src, "web", "node_modules", "lib", "a.js"), "js");
        var engine = new BackupEngine(new FakeKnownFolders([]));

        var plan = await engine.PlanAsync(new BackupOptions { Folders = [src], DestinationRoot = tmp.Sub("usb"), SkipJunk = true });
        var result = await engine.RunAsync(plan);

        var stored = Path.Combine(result.BackupDirectory, result.Manifest.Items[0].StoredPath);
        Assert.True(File.Exists(Path.Combine(stored, "keep.txt")));
        Assert.False(File.Exists(Path.Combine(stored, "Thumbs.db")));
        Assert.False(Directory.Exists(Path.Combine(stored, "web", "node_modules")));
        Assert.Equal(2, result.Manifest.Items[0].JunkCount);

        var all = await engine.PlanAsync(new BackupOptions { Folders = [src], DestinationRoot = tmp.Sub("usb2") });
        Assert.Equal(3, all.TotalFiles); // without the option nothing is skipped
    }
}
