using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SafeRestorer.Core;

public sealed record WingetExportResult(bool Success, int PackageCount, string Message);

public sealed record WingetPackage(string Id);

public interface IWingetService
{
    Task<WingetExportResult> ExportAsync(string outputFile, CancellationToken ct);
}

/// <summary>
/// Saves the list of installed programs with <c>winget export</c>, so they can be reinstalled after a
/// clean Windows install. Installed programs themselves cannot be copied reliably (registry, services).
/// </summary>
public sealed class WingetService : IWingetService
{
    private static readonly TimeSpan ExportTimeout = TimeSpan.FromMinutes(3);

    public async Task<WingetExportResult> ExportAsync(string outputFile, CancellationToken ct)
    {
        // --source winget: only the community repository; --disable-interactivity: never wait for a prompt.
        var psi = new ProcessStartInfo("winget")
        {
            ArgumentList = { "export", "-o", outputFile, "--source", "winget", "--disable-interactivity" },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new Win32Exception();
        }
        catch (Win32Exception)
        {
            return new(false, 0, "winget-missing");
        }

        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ExportTimeout);
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                ct.ThrowIfCancellationRequested();
                return new(false, 0, "winget-timeout");
            }

            // winget returns non-zero when some apps are not in the repository, but the file is still useful.
            if (File.Exists(outputFile))
            {
                var count = ReadPackages(outputFile).Count;
                return new(count > 0, count, count > 0 ? "ok" : "winget-empty");
            }

            var text = (await output + "\n" + await error).Trim();
            return new(false, 0, string.IsNullOrWhiteSpace(text) ? $"winget-exit-{process.ExitCode}" : text);
        }
    }

    /// <summary>Package ids listed in a winget export file.</summary>
    public static IReadOnlyList<WingetPackage> ReadPackages(string file)
    {
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(file));
            return (root?["Sources"]?.AsArray() ?? [])
                .SelectMany(s => s?["Packages"]?.AsArray() ?? [])
                .Select(p => p?["PackageIdentifier"]?.GetValue<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(id => new WingetPackage(id!))
                .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>Writes a copy of the export file containing only the selected packages.</summary>
    public static void WriteFiltered(string sourceFile, IEnumerable<string> selectedIds, string outputFile)
    {
        var selected = new HashSet<string>(selectedIds, StringComparer.OrdinalIgnoreCase);
        var root = JsonNode.Parse(File.ReadAllText(sourceFile))!.AsObject();
        foreach (var source in root["Sources"]?.AsArray() ?? [])
        {
            if (source?["Packages"] is not JsonArray packages) continue;
            for (var i = packages.Count - 1; i >= 0; i--)
            {
                var id = packages[i]?["PackageIdentifier"]?.GetValue<string>();
                if (id is null || !selected.Contains(id)) packages.RemoveAt(i);
            }
        }
        File.WriteAllText(outputFile, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Opens a visible console running <c>winget import</c>. The user sees every prompt (license
    /// agreements, UAC) and answers it themselves; nothing is accepted on their behalf.
    /// </summary>
    public static bool LaunchImport(string importFile)
    {
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe")
            {
                ArgumentList = { "/k", "winget", "import", "-i", importFile, "--no-upgrade" },
                UseShellExecute = true,
            });
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    public static bool IsAvailable()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("winget", "--version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            });
            if (p is null) return false;
            return p.WaitForExit(10_000) && p.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
