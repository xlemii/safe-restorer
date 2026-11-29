using System.Text;
using SafeRestorer.Core;

namespace SafeRestorer.Tests;

public class BookmarkTests
{
    private const string ChromeJson = """
        {
          "checksum": "x",
          "roots": {
            "bookmark_bar": { "type": "folder", "name": "Bookmarks bar", "children": [
              { "type": "url", "name": "Example", "url": "https://example.com/" },
              { "type": "folder", "name": "Work", "children": [
                { "type": "url", "name": "Docs & Notes", "url": "https://docs.example.com/?a=1&b=2" }
              ] }
            ] },
            "other": { "type": "folder", "name": "Other bookmarks", "children": [] },
            "synced": { "type": "folder", "name": "Mobile bookmarks", "children": [] }
          },
          "version": 1
        }
        """;

    private const string FirefoxJson = """
        { "title": "", "type": "text/x-moz-place-container", "root": "placesRoot", "children": [
          { "title": "", "type": "text/x-moz-place-container", "root": "toolbarFolder", "children": [
            { "title": "MDN", "type": "text/x-moz-place", "uri": "https://developer.mozilla.org/" },
            { "type": "text/x-moz-place-separator" },
            { "title": "Recent", "type": "text/x-moz-place", "uri": "place:sort=8" }
          ] },
          { "title": "", "type": "text/x-moz-place-container", "root": "unfiledBookmarksFolder", "children": [] }
        ] }
        """;

    /// <summary>Wraps bytes into a mozLz4 file using a literals-only LZ4 block (valid, just not compressed).</summary>
    private static byte[] MozLz4File(byte[] payload)
    {
        var block = new List<byte>();
        var length = payload.Length;
        if (length < 15) block.Add((byte)(length << 4));
        else
        {
            block.Add(0xF0);
            var rest = length - 15;
            while (rest >= 255) { block.Add(255); rest -= 255; }
            block.Add((byte)rest);
        }
        block.AddRange(payload);
        return [.. "mozLz40\0"u8.ToArray(), .. BitConverter.GetBytes(payload.Length), .. block];
    }

    private static (string Local, string Roaming) FakeProfiles(TempDir tmp)
    {
        var local = tmp.Sub("Local");
        var roaming = tmp.Sub("Roaming");
        TempDir.WriteFile(Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Bookmarks"), ChromeJson);
        TempDir.WriteFile(Path.Combine(local, "Google", "Chrome", "User Data", "Profile 2", "Bookmarks"), ChromeJson);
        TempDir.WriteFile(Path.Combine(local, "Google", "Chrome", "User Data", "System Profile", "Bookmarks"), ChromeJson); // not a real profile
        TempDir.WriteFile(Path.Combine(roaming, "Opera Software", "Opera Stable", "Bookmarks"), ChromeJson);
        var ff = tmp.Sub("Roaming", "Mozilla", "Firefox", "Profiles", "abc123.default-release", "bookmarkbackups");
        File.WriteAllBytes(Path.Combine(ff, "bookmarks-2026-11-01.jsonlz4"), MozLz4File(Encoding.UTF8.GetBytes(FirefoxJson)));
        return (local, roaming);
    }

    [Fact]
    public void Finds_profiles_of_supported_browsers()
    {
        using var tmp = new TempDir();
        var (local, roaming) = FakeProfiles(tmp);
        var found = BrowserBookmarks.Find(local, roaming);

        Assert.Equal(["Chrome", "Chrome (Profile 2)", "Opera", "Firefox (default-release)"],
            found.Select(f => f.DisplayName));
    }

    [Fact]
    public void Exports_html_that_browsers_can_import()
    {
        using var tmp = new TempDir();
        var (local, roaming) = FakeProfiles(tmp);
        var outDir = Path.Combine(tmp.Path, "out");

        var exports = BrowserBookmarks.Export(BrowserBookmarks.Find(local, roaming), outDir);

        Assert.Equal(4, exports.Count);
        var chrome = exports[0];
        Assert.Equal(2, chrome.Count);
        var html = File.ReadAllText(Path.Combine(outDir, chrome.FileName));
        Assert.StartsWith("<!DOCTYPE NETSCAPE-Bookmark-file-1>", html);
        Assert.Contains("<DT><H3>Work</H3>", html);
        Assert.Contains("HREF=\"https://docs.example.com/?a=1&amp;b=2\"", html); // escaped
        Assert.Contains(">Docs &amp; Notes</A>", html);
        Assert.DoesNotContain("Other bookmarks", html); // empty folders are left out

        var firefox = exports.Single(e => e.Source.Browser == "Firefox");
        Assert.Equal(1, firefox.Count); // separator and "place:" query are skipped
        Assert.Contains("Bookmarks Toolbar", File.ReadAllText(Path.Combine(outDir, firefox.FileName)));
    }

    [Fact]
    public void Lz4_block_with_a_back_reference()
    {
        // "abc" as literals, then a match of 9 bytes at offset 3 -> "abcabcabcabc".
        byte[] block = [0x35, (byte)'a', (byte)'b', (byte)'c', 0x03, 0x00];
        Assert.Equal("abcabcabcabc", Encoding.ASCII.GetString(MozLz4.DecompressBlock(block, 12)));
    }

    [Fact]
    public async Task Backup_saves_bookmarks_into_the_backup()
    {
        using var tmp = new TempDir();
        var (local, roaming) = FakeProfiles(tmp);
        var src = tmp.Sub("src");
        TempDir.WriteFile(Path.Combine(src, "a.txt"), "a");
        var engine = new BackupEngine(new FakeKnownFolders([]));
        var result = await engine.RunAsync(await engine.PlanAsync(new BackupOptions
        {
            Folders = [src], DestinationRoot = tmp.Sub("usb"), BookmarkSources = BrowserBookmarks.Find(local, roaming),
        }));

        Assert.Equal(4, result.Bookmarks.Count);
        var manifest = ManifestSerializer.Load(Path.Combine(result.BackupDirectory, BackupManifest.FileName));
        Assert.Equal(4, manifest.BookmarkFiles.Count);
        Assert.All(manifest.BookmarkFiles, f => Assert.True(File.Exists(Path.Combine(result.BackupDirectory, f))));
        Assert.Contains("Bookmarks: 4 HTML files", File.ReadAllText(result.LogPath!));
    }

    [Fact]
    public void Damaged_file_is_skipped_not_fatal()
    {
        using var tmp = new TempDir();
        var bad = TempDir.WriteFile(Path.Combine(tmp.Path, "Bookmarks"), "{ not json");
        var exports = BrowserBookmarks.Export([new BookmarkSource("Chrome", "Default", bad, BookmarkFormat.ChromiumJson)],
            Path.Combine(tmp.Path, "out"));
        Assert.Empty(exports);
    }
}
