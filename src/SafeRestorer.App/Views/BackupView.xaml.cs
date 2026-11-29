using System.IO;
using System.Windows;
using System.Windows.Controls;
using SafeRestorer.App.ViewModels;

namespace SafeRestorer.App.Views;

public partial class BackupView : UserControl
{
    public BackupView() => InitializeComponent();

    /// <summary>Folders dragged from Explorer (files are ignored).</summary>
    private static string[] DroppedFolders(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths
            ? paths.Where(Directory.Exists).ToArray()
            : [];

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        UpdateDrag(e);
        DropOverlay.Visibility = e.Effects == DragDropEffects.Copy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDragOver(object sender, DragEventArgs e) => UpdateDrag(e);

    private void OnDragLeave(object sender, DragEventArgs e) => DropOverlay.Visibility = Visibility.Collapsed;

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (DataContext is not BackupViewModel vm) return;
        foreach (var folder in DroppedFolders(e)) vm.AddFolder(folder);
        e.Handled = true;
    }

    private static void UpdateDrag(DragEventArgs e)
    {
        e.Effects = DroppedFolders(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
}
