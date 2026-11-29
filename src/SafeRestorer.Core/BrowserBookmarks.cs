using System.Net;
using System.Text;
using System.Text.Json;

namespace SafeRestorer.Core;

public enum BookmarkFormat
{
    /// <summary>Chrome, Edge, Brave, Vivaldi, Opera: a JSON file called "Bookmarks".</summary>
    ChromiumJson,
    /// <summary>Firefox: the newest automatic bookmark backup (.jsonlz4, LZ4-compressed JSON).</summary>
    FirefoxJsonLz4,
}

public sealed record BookmarkSource(string Browser, string Profile, string FilePath, BookmarkFormat Format)
{
    public string DisplayName => Profile is "" or "Default" ? Browser : $"{Browser} ({Profile})";
}

public sealed record Bookmark(string Title, string Url);

public sealed class BookmarkFolder(string title)
{
    public string Title { get; } = title;
    public List<Bookmark> Links { get; } = [];
    public List<BookmarkFolder> Folders { get; } = [];
    public int Count => Links.Count + Folders.Sum(f => f.Count);
}

public sealed record BookmarkExport(BookmarkSource Source, string FileName, int Count);

/// <summary>
/// Saves browser bookmarks as standard HTML bookmark files that every browser can import.
/// Only bookmark files are read: no passwords, history, cookies or other profile data.
/// </summary>
public static class BrowserBookmarks
{
    public const string FolderName = "bookmarks";

    private static readonly (string Browser, string[] UserData, bool Roaming)[] Chromium =
    [
        ("Chrome", ["Google", "Chrome", "User Data"], false),
        ("Edge", ["Microsoft", "Edge", "User Data"], false),
        ("Brave", ["BraveSoftware", "Brave-Browser", "User Data"], false),
        ("Vivaldi", ["Vivaldi", "User Data"], false),
    ];

    private static readonly (string Browser, string[] Dir)[] Opera =
    [
        ("Opera", ["Opera Software", "Opera Stable"]),
        ("Opera GX", ["Opera Software", "Opera GX Stable"]),
    ];

    /// <summary>Finds bookmark files of installed browsers (every profile).</summary>
    public static IReadOnlyList<BookmarkSource> Find(string localAppData, string roamingAppData)
    {
        var found = new List<BookmarkSource>();

        foreach (var (browser, parts, _) in Chromium)
        {
            var userData = Path.Combine([localAppData, .. parts]);
            foreach (var profile in SafeDirectories(userData))
            {
                var name = Path.GetFileName(profile);
                if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal)) continue;
                var file = Path.Combine(profile, "Bookmarks");
                if (File.Exists(file)) found.Add(new(browser, name, file, BookmarkFormat.ChromiumJson));
            }
        }

        foreach (var (browser, parts) in Opera)
        {
            var file = Path.Combine([roamingAppData, .. parts, "Bookmarks"]);
            if (File.Exists(file)) found.Add(new(browser, "", file, BookmarkFormat.ChromiumJson));
        }

        foreach (var profile in SafeDirectories(Path.Combine(roamingAppData, "Mozilla", "Firefox", "Profiles")))
        {
            var newest = SafeFiles(Path.Combine(profile, "bookmarkbackups"), "*.jsonlz4")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (newest is null) continue;
            var name = Path.GetFileName(profile);
            var dot = name.IndexOf('.');
            found.Add(new("Firefox", dot >= 0 ? name[(dot + 1)..] : name, newest, BookmarkFormat.FirefoxJsonLz4));
        }

        return found;
    }

    public static IReadOnlyList<BookmarkSource> FindForCurrentUser() => Find(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>Writes one HTML file per browser profile into <paramref name="outputDir"/>.</summary>
    public static IReadOnlyList<BookmarkExport> Export(IEnumerable<BookmarkSource> sources, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var exports = new List<BookmarkExport>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            BookmarkFolder root;
            try
            {
                root = Read(source);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                           or InvalidDataException or KeyNotFoundException or InvalidOperationException)
            {
                continue; // a damaged or locked file must not stop the backup
            }

            var baseName = PathUtil.SafeName($"bookmarks-{source.Browser}-{(source.Profile == "" ? "Default" : source.Profile)}", 80);
            var fileName = baseName + ".html";
            for (var n = 2; !used.Add(fileName); n++) fileName = $"{baseName}-{n}.html";
            File.WriteAllText(Path.Combine(outputDir, fileName), ToHtml(root, $"{source.DisplayName} bookmarks"),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            exports.Add(new BookmarkExport(source, fileName, root.Count));
        }
        return exports;
    }

    public static BookmarkFolder Read(BookmarkSource source)
    {
        var bytes = ReadShared(source.FilePath);
        return source.Format == BookmarkFormat.ChromiumJson
            ? ParseChromium(bytes)
            : ParseFirefox(MozLz4.Decompress(bytes));
    }

    internal static BookmarkFolder ParseChromium(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new BookmarkFolder("Bookmarks");
        foreach (var rootNode in doc.RootElement.GetProperty("roots").EnumerateObject())
        {
            if (rootNode.Value.ValueKind != JsonValueKind.Object) continue; // e.g. "sync_transaction_version"
            var folder = ChromiumNode(rootNode.Value);
            if (folder is BookmarkFolder f && f.Count > 0) result.Folders.Add(f);
        }
        return result;
    }

    private static object? ChromiumNode(JsonElement node)
    {
        var name = node.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        var type = node.TryGetProperty("type", out var t) ? t.GetString() : null;
        if (type == "url")
            return node.TryGetProperty("url", out var u) && u.GetString() is { Length: > 0 } url ? new Bookmark(name, url) : null;

        var folder = new BookmarkFolder(name);
        if (node.TryGetProperty("children", out var children))
            foreach (var child in children.EnumerateArray())
                Add(folder, ChromiumNode(child));
        return folder;
    }

    internal static BookmarkFolder ParseFirefox(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = FirefoxNode(doc.RootElement) as BookmarkFolder ?? new BookmarkFolder("Bookmarks");
        var result = new BookmarkFolder("Bookmarks");
        // Firefox wraps everything in an unnamed root with menu / toolbar / unfiled / mobile folders.
        foreach (var folder in root.Folders.Where(f => f.Count > 0)) result.Folders.Add(folder);
        result.Links.AddRange(root.Links);
        return result;
    }

    private static object? FirefoxNode(JsonElement node)
    {
        var title = node.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
        var type = node.TryGetProperty("type", out var ty) ? ty.GetString() : null;
        switch (type)
        {
            case "text/x-moz-place":
                var url = node.TryGetProperty("uri", out var u) ? u.GetString() : null;
                return string.IsNullOrEmpty(url) || url.StartsWith("place:", StringComparison.Ordinal) ? null : new Bookmark(title, url);
            case "text/x-moz-place-container":
                var folder = new BookmarkFolder(FirefoxFolderName(node, title));
                if (node.TryGetProperty("children", out var children))
                    foreach (var child in children.EnumerateArray())
                        Add(folder, FirefoxNode(child));
                return folder;
            default:
                return null; // separators and unknown items
        }
    }

    private static string FirefoxFolderName(JsonElement node, string title)
    {
        if (title.Length > 0) return title;
        var root = node.TryGetProperty("root", out var r) ? r.GetString() : null;
        return root switch
        {
            "toolbarFolder" => "Bookmarks Toolbar",
            "bookmarksMenuFolder" => "Bookmarks Menu",
            "unfiledBookmarksFolder" => "Other Bookmarks",
            "mobileFolder" => "Mobile Bookmarks",
            _ => "Bookmarks",
        };
    }

    private static void Add(BookmarkFolder folder, object? item)
    {
        switch (item)
        {
            case Bookmark b: folder.Links.Add(b); break;
            case BookmarkFolder f when f.Count > 0: folder.Folders.Add(f); break;
        }
    }

    /// <summary>Netscape bookmark file: the format all browsers import ("Import bookmarks from HTML").</summary>
    public static string ToHtml(BookmarkFolder root, string title)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n");
        sb.Append("<!-- Saved by Safe Restorer. Import it in your browser: \"Import bookmarks\" > HTML file. -->\n");
        sb.Append("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n");
        sb.Append("<TITLE>").Append(WebUtility.HtmlEncode(title)).Append("</TITLE>\n");
        sb.Append("<H1>").Append(WebUtility.HtmlEncode(title)).Append("</H1>\n");
        WriteFolderBody(sb, root, 0);
        return sb.ToString();
    }

    private static void WriteFolderBody(StringBuilder sb, BookmarkFolder folder, int depth)
    {
        var pad = new string(' ', depth * 4);
        sb.Append(pad).Append("<DL><p>\n");
        foreach (var sub in folder.Folders)
        {
            sb.Append(pad).Append("    <DT><H3>").Append(WebUtility.HtmlEncode(sub.Title)).Append("</H3>\n");
            WriteFolderBody(sb, sub, depth + 1);
        }
        foreach (var link in folder.Links)
        {
            sb.Append(pad).Append("    <DT><A HREF=\"").Append(WebUtility.HtmlEncode(link.Url)).Append("\">")
              .Append(WebUtility.HtmlEncode(link.Title.Length > 0 ? link.Title : link.Url)).Append("</A>\n");
        }
        sb.Append(pad).Append("</DL><p>\n");
    }

    private static byte[] ReadShared(string path)
    {
        // Browsers keep the file open while running: read it without locking anything.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static IEnumerable<string> SafeDirectories(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetDirectories(path) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> SafeFiles(string path, string pattern)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetFiles(path, pattern) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>Firefox's "mozLz4" container: an 8-byte magic, the decompressed size, then one LZ4 block.</summary>
public static class MozLz4
{
    private static readonly byte[] Magic = "mozLz40\0"u8.ToArray();

    public static byte[] Decompress(byte[] data)
    {
        if (data.Length < 12 || !data.AsSpan(0, 8).SequenceEqual(Magic))
            throw new InvalidDataException("Not a mozLz4 file.");
        var size = BitConverter.ToInt32(data, 8);
        if (size is < 0 or > 512 * 1024 * 1024) throw new InvalidDataException("Unexpected size.");
        return DecompressBlock(data.AsSpan(12), size);
    }

    /// <summary>Standard LZ4 block decoding.</summary>
    public static byte[] DecompressBlock(ReadOnlySpan<byte> src, int outputSize)
    {
        var dst = new byte[outputSize];
        int s = 0, d = 0;
        while (s < src.Length)
        {
            int token = src[s++];
            var literals = token >> 4;
            if (literals == 15)
            {
                byte b;
                do { b = src[s++]; literals += b; } while (b == 255);
            }
            if (d + literals > dst.Length || s + literals > src.Length) throw new InvalidDataException("Corrupt LZ4 data.");
            src.Slice(s, literals).CopyTo(dst.AsSpan(d));
            s += literals;
            d += literals;
            if (s >= src.Length) break; // the last sequence has no match part

            var offset = src[s] | (src[s + 1] << 8);
            s += 2;
            if (offset == 0 || offset > d) throw new InvalidDataException("Corrupt LZ4 data.");
            var match = token & 15;
            if (match == 15)
            {
                byte b;
                do { b = src[s++]; match += b; } while (b == 255);
            }
            match += 4;
            if (d + match > dst.Length) throw new InvalidDataException("Corrupt LZ4 data.");
            for (var i = 0; i < match; i++, d++) dst[d] = dst[d - offset]; // may overlap: copy byte by byte
        }
        return d == dst.Length ? dst : dst[..d];
    }
}
