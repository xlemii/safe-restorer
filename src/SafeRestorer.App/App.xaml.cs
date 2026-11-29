using System.Windows;
using System.Windows.Threading;
using SafeRestorer.App.Infrastructure;
using SafeRestorer.App.ViewModels;
using SafeRestorer.App.Views;

namespace SafeRestorer.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

#if DEBUG
        if (e.Args is ["--snapshot", var outDir, var source, var destination])
        {
            ThemeManager.Apply("dark");
            Loc.Instance.Apply();
            _ = DebugSnapshot.RunAsync(outDir, source, destination);
            return;
        }
        if (e.Args is ["--readme-shots", var shotsDir, var demoRoot])
        {
            ThemeManager.Apply("dark");
            Loc.Instance.Apply();
            _ = DebugSnapshot.RunReadmeAsync(shotsDir, demoRoot);
            return;
        }
#endif
        var settings = AppSettings.Load();
        Loc.Instance.Apply();
        ThemeManager.Apply(settings.Theme);

        var window = new MainWindow { DataContext = new MainViewModel(settings) };
        window.RestorePlacement(settings.Window);
        window.Closing += (_, _) =>
        {
            settings.Window = window.CurrentPlacement();
            settings.Save();
        };
        MainWindow = window;
        window.Show();
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Dialogs.Error(e.Exception);
        e.Handled = true;
    }
}
