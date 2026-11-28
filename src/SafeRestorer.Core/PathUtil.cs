namespace SafeRestorer.Core;

public static class PathUtil
{
    private static readonly StringComparison Cmp = StringComparison.OrdinalIgnoreCase;

    /// <summary>Full path without a trailing separator (except for drive roots like <c>C:\</c>).</summary>
    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (root is not null && full.Length > root.Length)
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full;
    }

    public static bool IsSame(string a, string b) => string.Equals(Normalize(a), Normalize(b), Cmp);

    /// <summary>True when <paramref name="path"/> equals <paramref name="parent"/> or lies inside it.</summary>
    public static bool IsSameOrInside(string path, string parent)
    {
        var p = Normalize(path);
        var root = Normalize(parent);
        if (string.Equals(p, root, Cmp)) return true;
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return p.StartsWith(prefix, Cmp);
    }

    /// <summary>Turns any text into a short, safe folder name.</summary>
    public static string SafeName(string name, int maxLength = 40)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var safe = new string(chars).Trim(' ', '.');
        if (safe.Length > maxLength) safe = safe[..maxLength].TrimEnd(' ', '.');
        return string.IsNullOrEmpty(safe) ? "folder" : safe;
    }

    /// <summary>Friendly name of a folder (for a drive root: the drive letter).</summary>
    public static string DisplayName(string path)
    {
        var normalized = Normalize(path);
        var name = Path.GetFileName(normalized);
        return string.IsNullOrEmpty(name) ? normalized.TrimEnd('\\') : name;
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
    }
}
