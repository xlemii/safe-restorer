using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace SafeRestorer.App.Infrastructure;

public sealed class AppSettings
{
    /// <summary>"system", "light" or "dark".</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Folders chosen in the last finished backup (for the "Same as last backup" button).</summary>
    public List<string> LastFolders { get; set; } = [];

    /// <summary>Files unticked in the last finished backup (full paths).</summary>
    public List<string> LastExcluded { get; set; } = [];

    /// <summary>Last window size and position (null until the window was closed once).</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>False for throwaway settings (debug snapshot) that must never overwrite the user's file.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Persist { get; set; } = true;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SafeRestorer", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new();
    }

    public void Save()
    {
        if (!Persist) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience only.
        }
    }
}

public static class ThemeManager
{
    public static bool IsDark { get; private set; } = true;

    public static void Apply(string theme)
    {
        IsDark = theme switch
        {
            "light" => false,
            "dark" => true,
            _ => SystemPrefersDark(),
        };

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(IsDark ? "Dark" : "Light")}.xaml"),
        };
        if (dictionaries.Count > 0) dictionaries[0] = palette;
        else dictionaries.Add(palette);

        foreach (Window window in Application.Current.Windows) ApplyTitleBar(window);
    }

    /// <summary>Makes the native title bar follow the theme (Windows 10 20H1+ / Windows 11).</summary>
    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var value = IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
    }

    private static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

public static class Dialogs
{
    private static Window? Owner => Application.Current?.MainWindow;

    public static IReadOnlyList<string> PickFolders(string title, bool multiple, string? initial = null)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = multiple };
        if (initial is not null && Directory.Exists(initial)) dialog.InitialDirectory = initial;
        return dialog.ShowDialog(Owner) == true ? dialog.FolderNames : [];
    }

    public static bool Confirm(string message) =>
        MessageBox.Show(Owner!, message, "Safe Restorer", MessageBoxButton.YesNo, MessageBoxImage.Question) ==
        MessageBoxResult.Yes;

    public static void Info(string message) =>
        MessageBox.Show(Owner!, message, "Safe Restorer", MessageBoxButton.OK, MessageBoxImage.Information);

    public static void Error(Exception ex) =>
        MessageBox.Show(Owner!, Loc.Instance.Format("Err_Generic", ex.Message), "Safe Restorer", MessageBoxButton.OK,
            MessageBoxImage.Error);

    public static void OpenInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    private static readonly string[] RunnableExtensions =
    [
        ".exe", ".msi", ".bat", ".cmd", ".com", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
        ".scr", ".pif", ".lnk", ".reg", ".hta", ".cpl", ".msc", ".jar",
    ];

    /// <summary>
    /// Opens a file with its default program, like a double-click in Explorer. Programs and scripts need a
    /// confirmation first. Files without an associated program are shown in Explorer instead.
    /// </summary>
    public static void OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        var ext = Path.GetExtension(path);
        if (RunnableExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase) &&
            !Confirm(Loc.Instance.Format("B_ConfirmRun", Path.GetFileName(path))))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path)!,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No program is associated with this file type: show it in Explorer.
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception inner) when (inner is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
            }
        }
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }
}

public static class AppInfo
{
    public const string RepositoryUrl = "https://github.com/xlemii/safe-restorer";

    public static string Version => Core.BackupEngine.AppVersion;

    /// <summary>True for the published single-file exe (the only build worth copying to a USB drive).</summary>
    public static bool IsSingleFile =>
        !File.Exists(Path.Combine(AppContext.BaseDirectory, "SafeRestorer.Core.dll"));

    public static bool RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // The user said no to the UAC prompt.
        }
    }
}

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}
