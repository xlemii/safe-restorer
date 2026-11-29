using System.Windows;
using System.Windows.Shell;

namespace SafeRestorer.App.Infrastructure;

/// <summary>Shows copy progress on the app's taskbar button (visible even when the window is minimized).</summary>
public static class TaskbarProgress
{
    /// <summary>Starts showing progress; disposing the result clears it.</summary>
    public static IDisposable Begin()
    {
        Update(info =>
        {
            info.ProgressState = TaskbarItemProgressState.Indeterminate;
            info.ProgressValue = 0;
        });
        return new Clearer();
    }

    public static void Set(double fraction) => Update(info =>
    {
        info.ProgressState = TaskbarItemProgressState.Normal;
        info.ProgressValue = Math.Clamp(fraction, 0, 1);
    });

    private static void Update(Action<TaskbarItemInfo> change)
    {
        if (Application.Current?.MainWindow is not { } window) return;
        window.TaskbarItemInfo ??= new TaskbarItemInfo();
        change(window.TaskbarItemInfo);
    }

    private sealed class Clearer : IDisposable
    {
        public void Dispose() => Update(info => info.ProgressState = TaskbarItemProgressState.None);
    }
}
