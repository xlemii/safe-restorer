using System.IO;
using System.Windows.Input;
using SafeRestorer.App.Infrastructure;
using SafeRestorer.Core;

namespace SafeRestorer.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private bool _isRestorePage;

    public MainViewModel(AppSettings settings)
    {
        _settings = settings;
        Backup = new BackupViewModel(settings);
        OpenRepositoryCommand = new RelayCommand(() => Dialogs.OpenUrl(AppInfo.RepositoryUrl));
        CheckUpdatesCommand = new AsyncCommand(CheckUpdatesAsync);

        // Started from a drive that already holds backups? Then the user most likely wants to restore.
        if (StartedNextToBackups()) IsRestorePage = true;
    }

    public BackupViewModel Backup { get; }
    public RestoreViewModel Restore { get; } = new();
    public ICommand OpenRepositoryCommand { get; }
    public ICommand CheckUpdatesCommand { get; }

    /// <summary>Asks GitHub for the newest release, only when the user clicks the button.</summary>
    private static async Task CheckUpdatesAsync()
    {
        LatestRelease? latest;
        try
        {
            latest = await UpdateChecker.GetLatestAsync(AppInfo.Version);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            Dialogs.Info(Loc.Instance.Format("U_Failed", ex.Message));
            return;
        }

        if (latest is null)
            Dialogs.Info(Loc.Instance.Format("U_Failed", "unexpected answer"));
        else if (UpdateChecker.IsNewer(latest, AppInfo.Version))
        {
            if (Dialogs.Confirm(Loc.Instance.Format("U_Available", latest.Tag, AppInfo.Version)))
                Dialogs.OpenUrl(latest.Url);
        }
        else
            Dialogs.Info(Loc.Instance.Format("U_Latest", AppInfo.Version));
    }
    public string VersionText => "v" + AppInfo.Version;

    public object CurrentPage => IsRestorePage ? Restore : Backup;

    public bool IsBackupPage { get => !_isRestorePage; set { if (value) IsRestorePage = false; } }

    public bool IsRestorePage
    {
        get => _isRestorePage;
        set
        {
            if (!Set(ref _isRestorePage, value)) return;
            Raise(nameof(IsBackupPage));
            Raise(nameof(CurrentPage));
            if (value) Restore.EnsureSearched();
        }
    }


    public bool IsThemeSystem { get => _settings.Theme == "system"; set { if (value) SetTheme("system"); } }
    public bool IsThemeLight { get => _settings.Theme == "light"; set { if (value) SetTheme("light"); } }
    public bool IsThemeDark { get => _settings.Theme == "dark"; set { if (value) SetTheme("dark"); } }


    private void SetTheme(string theme)
    {
        _settings.Theme = theme;
        _settings.Save();
        ThemeManager.Apply(theme);
        Raise(nameof(IsThemeSystem));
        Raise(nameof(IsThemeLight));
        Raise(nameof(IsThemeDark));
    }

    private static bool StartedNextToBackups()
    {
        try
        {
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            var root = exeDir is null ? null : Path.GetPathRoot(exeDir);
            if (root is null || PathUtil.IsSame(root, DriveService.SystemRoot)) return false;
            return Directory.Exists(Path.Combine(root, BackupEngine.AppFolderName, BackupEngine.BackupsFolderName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}
