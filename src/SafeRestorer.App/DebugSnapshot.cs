#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SafeRestorer.App.Infrastructure;
using SafeRestorer.App.ViewModels;
using SafeRestorer.App.Views;
using SafeRestorer.Core;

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
        var settings = new AppSettings { Theme = "dark", Persist = false };
        var vm = new MainViewModel(settings);
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 900, Left = -5000, Top = 0, ShowActivated = false };
        Application.Current.MainWindow = window;
        window.Show();

        vm.Backup.AddFolder(source);
        vm.Backup.SetDestination(destination);
        vm.Backup.ExportApps = false;
        vm.Backup.Name = "Test";
        await WaitUntil(() => !vm.Backup.IsScanning);
        var junkCheck = vm.Backup.Folders[0].SizeText;
        await Save(window, outDir, "1-backup-dark");

        vm.Backup.ShowPrograms = true;
        await WaitUntil(() => vm.Backup.ProgramsLoaded);
        await Save(window, outDir, "1b-program-preview");
        vm.Backup.ProgramFilter = "steam";
        await Save(window, outDir, "1c-program-preview-search");
        vm.Backup.ProgramFilter = "";
        vm.Backup.ShowPrograms = false;

        var folderRow = vm.Backup.Folders[0];
        var row = folderRow.Preview;
        row.ShowFiles = true;
        await WaitUntil(() => !row.IsLoading && row.Nodes.Count > 0);
        await Save(window, outDir, "1d-file-preview");

        // Expand two subfolders, untick one file in "Projekty": the folder shows a partial tick.
        var projects = row.Nodes.OfType<FolderNodeVm>().First(n => n.Name == "Projekty");
        projects.IsExpanded = true;
        var photos = row.Nodes.OfType<FolderNodeVm>().First(n => n.Name == "Zdjecia");
        photos.IsExpanded = true;
        // Image thumbnails: a real PNG gets one, a broken JPG keeps its badge.
        var images = row.Nodes.OfType<FileRowVm>().Where(f => f.IsImage).ToList();
        foreach (var image in images) _ = image.Thumbnail;
        var png = images.FirstOrDefault(f => f.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        _ = png?.LargePreview;
        await WaitUntil(() => png is null || (png.HasThumbnail && png.LargePreview is not null));
        await Task.Delay(500);
        var thumbCheck = $"png={png?.HasThumbnail} info={png?.PreviewInfo} brokenJpgThumb={images.Where(i => i.Name.EndsWith(".jpg")).Any(i => i.HasThumbnail)}";
        await Save(window, outDir, "1d2-thumbnails");
        var a11y = UnnamedControls(window).Select(u => "backup: " + u).ToList();

        row.ShowLargest = true;
        await Save(window, outDir, "1d3-largest");
        var largestCheck = string.Join(",", row.Nodes.OfType<FileRowVm>().Take(3).Select(f => f.DisplayName));
        row.ShowLargest = false;

        var readme = row.Nodes.OfType<FileRowVm>().First(f => f.Name == "readme.txt");
        readme.IsIncluded = false;
        await Save(window, outDir, "1e-partial-folder");
        var partial = projects.IsIncluded;

        // Put the file back and untick the whole "Zdjecia" folder: both photos must be left out.
        readme.IsIncluded = true;
        photos.IsIncluded = false;
        await Save(window, outDir, "1f-folder-unticked");
        var treeCheck = $"partial={partial?.ToString() ?? "null"} photos={photos.IsIncluded} excluded={folderRow.ExcludedCount}";
        projects.IsExpanded = false;
        await Save(window, outDir, "1g-collapsed");
        row.ShowFiles = false;

        vm.IsThemeLight = true;
        await Save(window, outDir, "2-backup-light");
        vm.IsThemeDark = true;

        vm.Backup.Verify = true;
        vm.Backup.StartCommand.Execute(null);
        await WaitUntil(() => vm.Backup.IsDone, 60);
        await Save(window, outDir, "4-backup-done");

        vm.Backup.NewBackupCommand.Execute(null);
        foreach (var folder in vm.Backup.Folders.ToList()) vm.Backup.RemoveFolderCommand.Execute(folder);
        vm.Backup.UseLastCommand.Execute(null);
        await WaitUntil(() => vm.Backup.Folders.Count > 0 && !vm.Backup.IsScanning);
        await Save(window, outDir, "4b-use-last");
        var useLast = string.Join(";", vm.Backup.Folders.Select(f => $"{System.IO.Path.GetFileName(f.Path)} unticked={f.ExcludedCount}"));

        // Second run: update the backup in place (nothing changed, so every file is already up to date).
        var canUpdate = vm.Backup.CanUpdate;
        vm.Backup.UpdateExisting = true;
        await Save(window, outDir, "4c-update-option");
        vm.Backup.StartCommand.Execute(null);
        await WaitUntil(() => vm.Backup.IsDone, 60);
        await Save(window, outDir, "4d-update-done");
        var updateCheck = $"canUpdate={canUpdate} lines={string.Join(" | ", vm.Backup.ResultLines.Where(l => l.StartsWith("Updated")))}";

        vm.IsRestorePage = true;
        await WaitUntil(() => !vm.Restore.IsSearching);
        vm.Restore.OpenLocation(destination);
        await Save(window, outDir, "5-restore");

        // Restore preview: untick one file, it must not be restored.
        var restorePreview = vm.Restore.Items[0].Preview;
        restorePreview.ShowFiles = true;
        await WaitUntil(() => !restorePreview.IsLoading && restorePreview.Nodes.Count > 0);
        var note = restorePreview.Nodes.OfType<FileRowVm>().First(f => f.Name == "notatka");
        note.IsIncluded = false;
        await Save(window, outDir, "5b-restore-preview");
        a11y.AddRange(UnnamedControls(window).Select(u => "restore: " + u));

        // Restore everything into one new folder (next to the screenshots), so files really get copied.
        var oneFolder = Path.Combine(outDir, "restored-all");
        vm.Restore.RestoreAllInto(oneFolder);
        await Save(window, outDir, "5c-all-into-one");

        vm.Restore.StartCommand.Execute(null);
        await WaitUntil(() => vm.Restore.IsDone, 60);
        await Save(window, outDir, "6-restore-done");

        File.WriteAllLines(Path.Combine(outDir, "a11y.txt"), a11y.Distinct());
        File.WriteAllText(Path.Combine(outDir, "result.txt"),
            $"update: {updateCheck}\nlargest: {largestCheck}\njunk: {junkCheck}\nthumbs: {thumbCheck}\ntree: {treeCheck}\nuseLast: {useLast}\nbackup: {vm.Backup.ResultTitle}\n{string.Join("\n", vm.Backup.ResultLines)}\nrestore: {vm.Restore.ResultTitle}\n{vm.Restore.ResultStats}\nerrors: {vm.Restore.ErrorLines.Count}\n");
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Screenshots for the README, made on neutral demo data:
    /// <c>SafeRestorer.exe --readme-shots &lt;outDir&gt; &lt;demoRoot&gt;</c> (demoRoot has Photos, Projects, USB).
    /// </summary>
    public static async Task RunReadmeAsync(string outDir, string demoRoot)
    {
        Directory.CreateDirectory(outDir);
        var settings = new AppSettings { Theme = "dark", Persist = false };
        var vm = new MainViewModel(settings);
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 860, Left = -5000, Top = 0, ShowActivated = false };
        Application.Current.MainWindow = window;
        window.Show();

        var usb = Path.Combine(demoRoot, "USB");
        vm.Backup.AddFolder(Path.Combine(demoRoot, "Photos"));
        vm.Backup.AddFolder(Path.Combine(demoRoot, "Projects"));
        vm.Backup.SetDestination(usb);
        vm.Backup.ExportApps = false;
        vm.Backup.Name = "Before reinstall";
        await WaitUntil(() => !vm.Backup.IsScanning);

        // Open the photo tree with thumbnails, one subfolder expanded and one photo unticked.
        var preview = vm.Backup.Folders[0].Preview;
        preview.ShowFiles = true;
        await WaitUntil(() => !preview.IsLoading && preview.Nodes.Count > 0);
        var summer = preview.Nodes.OfType<FolderNodeVm>().First(n => n.Name == "2025 Summer");
        summer.IsExpanded = true;
        var images = preview.Nodes.OfType<FileRowVm>().ToList();
        foreach (var image in images) _ = image.Thumbnail;
        await WaitUntil(() => images.Where(i => i.IsImage).All(i => i.HasThumbnail));
        images.First(i => i.Name == "lake.png").IsIncluded = false;
        await Task.Delay(400);
        await Save(window, outDir, "backup");

        vm.IsThemeLight = true;
        await Save(window, outDir, "backup-light");
        vm.IsThemeDark = true;
        preview.ShowFiles = false;

        vm.Backup.StartCommand.Execute(null);
        await WaitUntil(() => vm.Backup.IsDone, 60);
        await Save(window, outDir, "backup-done");

        // Neutral computer name in the demo backup.
        foreach (var manifestPath in Directory.EnumerateFiles(usb, BackupManifest.FileName, SearchOption.AllDirectories))
        {
            var manifest = ManifestSerializer.Load(manifestPath);
            manifest.ComputerName = "DEMO-PC";
            ManifestSerializer.Save(manifest, Path.GetDirectoryName(manifestPath)!);
        }

        vm.IsRestorePage = true;
        await WaitUntil(() => !vm.Restore.IsSearching);
        vm.Restore.OpenLocation(usb);
        await Task.Delay(400);
        await Save(window, outDir, "restore");
        Application.Current.Shutdown();
    }

    private static async Task WaitUntil(Func<bool> condition, int seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < until)
            await Task.Delay(100);
        await Task.Delay(300);
    }

    /// <summary>Visible controls that a screen reader would announce without a name.</summary>
    private static IEnumerable<string> UnnamedControls(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.ListBoxItem
                    or System.Windows.Controls.TextBox && child is UIElement { IsVisible: true } element)
            {
                var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(element);
                var name = peer?.GetName();
                if (string.IsNullOrWhiteSpace(name))
                    yield return $"{child.GetType().Name} (context: {(element as FrameworkElement)?.DataContext?.GetType().Name})";
            }
            foreach (var nested in UnnamedControls(child)) yield return nested;
        }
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
