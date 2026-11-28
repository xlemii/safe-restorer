#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SafeRestorer.App.Infrastructure;
using SafeRestorer.App.ViewModels;
using SafeRestorer.App.Views;

namespace SafeRestorer.App;

/// <summary>
/// Debug-only UI smoke test: <c>SafeRestorer.exe --snapshot &lt;outDir&gt; &lt;sourceFolder&gt; &lt;destFolder&gt;</c>.
/// Fills the pages, runs a real backup and restore on the given folders and saves PNGs of every state.
/// Not compiled into Release builds.
/// </summary>
internal static class DebugSnapshot
{
    public static async Task RunAsync(string outDir, string source, string destination)
    {
        Directory.CreateDirectory(outDir);
        var settings = new AppSettings { Language = "pl", Theme = "dark", Persist = false };
        var vm = new MainViewModel(settings);
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 900, Left = -5000, Top = 0, ShowActivated = false };
        Application.Current.MainWindow = window;
        window.Show();

        vm.Backup.AddFolder(source);
        vm.Backup.SetDestination(destination);
        vm.Backup.ExportApps = false;
        vm.Backup.Name = "Test";
        await WaitUntil(() => !vm.Backup.IsScanning);
        await Save(window, outDir, "1-backup-dark");

        vm.Backup.ShowPrograms = true;
        await WaitUntil(() => vm.Backup.ProgramsLoaded);
        await Save(window, outDir, "1b-program-preview");
        vm.Backup.ProgramFilter = "steam";
        await Save(window, outDir, "1c-program-preview-search");
        vm.Backup.ProgramFilter = "";
        vm.Backup.ShowPrograms = false;

        vm.Backup.Folders[0].ShowFiles = true;
        await Save(window, outDir, "1d-file-preview");
        // Untick the biggest file: it must be left out of the backup.
        var biggest = vm.Backup.Folders[0].Files.OrderByDescending(f => f.File.Length).First();
        biggest.IsIncluded = false;
        await Save(window, outDir, "1e-file-unticked");
        vm.Backup.Folders[0].ShowFiles = false;

        vm.IsThemeLight = true;
        await Save(window, outDir, "2-backup-light");
        vm.IsEnglish = true;
        await Save(window, outDir, "3-backup-light-en");
        vm.IsPolish = true;
        vm.IsThemeDark = true;

        vm.Backup.StartCommand.Execute(null);
        await WaitUntil(() => vm.Backup.IsDone, 60);
        await Save(window, outDir, "4-backup-done");

        vm.Backup.NewBackupCommand.Execute(null);
        foreach (var row in vm.Backup.Folders.ToList()) vm.Backup.RemoveFolderCommand.Execute(row);
        vm.Backup.UseLastCommand.Execute(null);
        await WaitUntil(() => vm.Backup.Folders.Count > 0 && !vm.Backup.IsScanning);
        await Save(window, outDir, "4b-use-last");
        var useLast = string.Join(";", vm.Backup.Folders.Select(f => f.Path));

        vm.IsRestorePage = true;
        await WaitUntil(() => !vm.Restore.IsSearching);
        vm.Restore.OpenLocation(destination);
        await Save(window, outDir, "5-restore");

        vm.Restore.StartCommand.Execute(null);
        await WaitUntil(() => vm.Restore.IsDone, 60);
        await Save(window, outDir, "6-restore-done");

        File.WriteAllText(Path.Combine(outDir, "result.txt"),
            $"useLast: {useLast}\nbackup: {vm.Backup.ResultTitle}\n{string.Join("\n", vm.Backup.ResultLines)}\nrestore: {vm.Restore.ResultTitle}\n{vm.Restore.ResultStats}\nerrors: {vm.Restore.ErrorLines.Count}\n");
        Application.Current.Shutdown();
    }

    private static async Task WaitUntil(Func<bool> condition, int seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < until)
            await Task.Delay(100);
        await Task.Delay(300);
    }

    private static async Task Save(Window window, string dir, string name)
    {
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var content = (FrameworkElement)window.Content;
        content.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle((Brush)Application.Current.Resources["WindowBrush"], null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            dc.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        await using var stream = File.Create(Path.Combine(dir, name + ".png"));
        encoder.Save(stream);
    }
}
#endif
