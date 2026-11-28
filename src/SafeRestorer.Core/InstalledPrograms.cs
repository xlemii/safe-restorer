using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SafeRestorer.Core;

/// <summary>One program from Windows "Installed apps" (the uninstall entries in the registry).</summary>
public sealed record InstalledProgram(string Name, string Version, string Publisher, string Url);

/// <summary>Raw values of one uninstall registry entry (separate type so filtering can be tested).</summary>
public sealed record UninstallEntry(
    string? DisplayName,
    string? DisplayVersion,
    string? Publisher,
    string? Url,
    bool SystemComponent,
    string? ParentKeyName,
    string? ReleaseType);

public interface IInstalledProgramsSource
{
    IReadOnlyList<InstalledProgram> Read();
}

/// <summary>
/// Reads the list of installed programs (the same list as Settings → Apps). Read-only: nothing is
/// uninstalled or changed.
/// </summary>
public sealed partial class RegistryInstalledProgramsSource : IInstalledProgramsSource
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public IReadOnlyList<InstalledProgram> Read()
    {
        var entries = new List<UninstallEntry>();
        foreach (var (hive, view) in new[]
                 {
                     (RegistryHive.LocalMachine, RegistryView.Registry64),
                     (RegistryHive.LocalMachine, RegistryView.Registry32),
                     (RegistryHive.CurrentUser, RegistryView.Default),
                 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(UninstallPath);
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var key = uninstall.OpenSubKey(name);
                    if (key is null) continue;
                    entries.Add(new UninstallEntry(
                        key.GetValue("DisplayName") as string,
                        key.GetValue("DisplayVersion") as string,
                        key.GetValue("Publisher") as string,
                        (key.GetValue("URLInfoAbout") ?? key.GetValue("HelpLink")) as string,
                        key.GetValue("SystemComponent") is int sc && sc == 1,
                        key.GetValue("ParentKeyName") as string,
                        key.GetValue("ReleaseType") as string));
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // A hive we may not read: skip it.
            }
        }

        return InstalledProgramsFilter.Apply(entries);
    }
}

public static partial class InstalledProgramsFilter
{
    private static readonly string[] SkippedReleaseTypes = ["Update", "Hotfix", "Security Update", "ServicePack"];

    /// <summary>Drops system components, updates and hotfixes; removes duplicates; sorts by name.</summary>
    public static IReadOnlyList<InstalledProgram> Apply(IEnumerable<UninstallEntry> entries) =>
        entries
            .Where(e => !string.IsNullOrWhiteSpace(e.DisplayName))
            .Where(e => !e.SystemComponent)
            .Where(e => string.IsNullOrEmpty(e.ParentKeyName))
            .Where(e => e.ReleaseType is null || !SkippedReleaseTypes.Contains(e.ReleaseType, StringComparer.OrdinalIgnoreCase))
            .Where(e => !KbUpdate().IsMatch(e.DisplayName!))
            .Select(e => new InstalledProgram(
                e.DisplayName!.Trim(),
                e.DisplayVersion?.Trim() ?? "",
                e.Publisher?.Trim() ?? "",
                CleanUrl(e.Url)))
            .GroupBy(p => (p.Name.ToUpperInvariant(), p.Version))
            .Select(g => g.First())
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private static string CleanUrl(string? url)
    {
        url = url?.Trim() ?? "";
        return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
               url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? url
            : "";
    }

    [GeneratedRegex(@"\(KB\d{6,}\)|^Security Update|^Update for", RegexOptions.IgnoreCase)]
    private static partial Regex KbUpdate();
}

/// <summary>
/// Conservative match between a program's display name and winget package ids. It only says "yes" when
/// the names are clearly the same, so a program is never wrongly marked as installable automatically.
/// </summary>
public static partial class WingetMatcher
{
    public static bool IsInWinget(InstalledProgram program, IReadOnlyCollection<string> wingetIds)
    {
        if (wingetIds.Count == 0) return false;
        var name = NormalizeName(program.Name);
        if (name.Length == 0) return false;

        foreach (var id in wingetIds)
        {
            var parts = id.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(Normalize).ToArray();
            if (parts.Length == 0) continue;
            var last = parts[^1];
            var firstLast = parts.Length > 1 ? parts[0] + last : last;
            var all = string.Concat(parts);
            if (name == last || name == firstLast || name == all) return true;
        }
        return false;
    }

    /// <summary>"Mozilla Firefox (x64 pl) 132.0.1" → "mozillafirefox".</summary>
    internal static string NormalizeName(string name)
    {
        var withoutBrackets = Brackets().Replace(name, " ");
        var tokens = withoutBrackets.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !VersionToken().IsMatch(t))
            .Where(t => !Noise.Contains(t, StringComparer.OrdinalIgnoreCase));
        return Normalize(string.Concat(tokens));
    }

    private static readonly string[] Noise = ["x64", "x86", "64-bit", "32-bit", "-", "–"];

    private static string Normalize(string text) =>
        new(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"^v?\d+([.\-_]\d+)+[a-z]?$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionToken();
}

/// <summary>Texts used in the program list file (supplied by the UI in the user's language).</summary>
public sealed record ProgramListLabels(
    string FileName,
    string Title,
    string Intro,
    string ManualSection,
    string WingetSection,
    string AllSection,
    string Name,
    string Version,
    string Publisher,
    string Website)
{
    public static ProgramListLabels English { get; } = new(
        "installed-programs.txt",
        "Safe Restorer – installed programs",
        "Read-only list made before reinstalling Windows. Nothing was uninstalled.",
        "To download manually",
        "Safe Restorer can reinstall these with winget",
        "Installed programs",
        "Name", "Version", "Publisher", "Website");
}

public static class ProgramListWriter
{
    private const int NameWidth = 46;
    private const int VersionWidth = 18;
    private const int PublisherWidth = 30;

    /// <summary>Writes a Notepad-friendly text file (UTF-8 with BOM, CRLF line endings).</summary>
    public static void Write(string path, IReadOnlyList<InstalledProgram> programs, IReadOnlyCollection<string> wingetIds,
        ProgramListLabels labels, string computerName, DateTimeOffset createdAt)
    {
        var sb = new StringBuilder();
        sb.Append(labels.Title).Append("\r\n");
        sb.Append(new string('=', labels.Title.Length)).Append("\r\n");
        sb.Append($"{computerName} · {createdAt:yyyy-MM-dd HH:mm}").Append("\r\n");
        sb.Append(labels.Intro).Append("\r\n\r\n");

        if (wingetIds.Count > 0)
        {
            var inWinget = programs.Where(p => WingetMatcher.IsInWinget(p, wingetIds)).ToList();
            var manual = programs.Except(inWinget).ToList();
            AppendSection(sb, labels.ManualSection, manual, labels);
            AppendSection(sb, labels.WingetSection, inWinget, labels);
        }
        else
        {
            AppendSection(sb, labels.AllSection, programs, labels);
        }

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static void AppendSection(StringBuilder sb, string title, IReadOnlyList<InstalledProgram> programs,
        ProgramListLabels labels)
    {
        sb.Append($"=== {title} ({programs.Count}) ===").Append("\r\n\r\n");
        if (programs.Count == 0)
        {
            sb.Append("-\r\n\r\n");
            return;
        }

        sb.Append(Row(labels.Name, labels.Version, labels.Publisher, labels.Website)).Append("\r\n");
        sb.Append(new string('-', NameWidth + VersionWidth + PublisherWidth + 12)).Append("\r\n");
        foreach (var p in programs)
            sb.Append(Row(p.Name, p.Version, p.Publisher, p.Url)).Append("\r\n");
        sb.Append("\r\n");
    }

    private static string Row(string name, string version, string publisher, string url) =>
        (Fit(name, NameWidth) + "  " + Fit(version, VersionWidth) + "  " + Fit(publisher, PublisherWidth) + "  " + url)
        .TrimEnd();

    private static string Fit(string text, int width) =>
        text.Length > width ? text[..(width - 1)] + "…" : text.PadRight(width);
}
