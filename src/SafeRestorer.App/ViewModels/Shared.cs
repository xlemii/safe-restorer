using System.Collections.ObjectModel;
using SafeRestorer.App.Infrastructure;
using SafeRestorer.Core;

namespace SafeRestorer.App.ViewModels;

public enum PageState
{
    Edit,
    Running,
    Done,
}

/// <summary>Live progress of a copy operation, formatted for the UI.</summary>
public sealed class ProgressVm : ObservableObject
{
    private CopyProgress? _last;
    private string _title = "";

    public string Title { get => _title; set => Set(ref _title, value); }
    public double Percent => (_last?.Fraction ?? 0) * 100;
    public string PercentText => $"{Math.Floor(Percent):0}%";

    public string Stats => _last is null ? "" :
        Loc.Instance.Format("P_Stats", PathUtil.FormatBytes(_last.CopiedBytes), PathUtil.FormatBytes(_last.TotalBytes),
            PathUtil.FormatBytes((long)_last.BytesPerSecond)) + " · " +
        Loc.Instance.Format("P_Files", Math.Min(_last.ProcessedFiles + 1, Math.Max(_last.TotalFiles, 1)), _last.TotalFiles);

    /// <summary>"about 4 min left" (empty until the speed is known).</summary>
    public string RemainingText => _last?.Remaining is { } left ? FormatRemaining(left) : "";

    public static string FormatRemaining(TimeSpan left) =>
        left.TotalSeconds < 60 ? Loc.Instance["P_LeftUnderMinute"]
        : left.TotalHours < 1 ? Loc.Instance.Format("P_LeftMinutes", Math.Ceiling(left.TotalMinutes))
        : Loc.Instance.Format("P_LeftHours", (int)left.TotalHours, left.Minutes);

    public string Current => _last is null ? "" :
        _last.CurrentItem == "winget" ? Loc.Instance["P_Winget"] :
        _last.CurrentItem == "programs" ? Loc.Instance["P_Programs"] :
        _last.CurrentItem == "bookmarks" ? Loc.Instance["P_Bookmarks"] :
        string.IsNullOrEmpty(_last.CurrentFile) ? _last.CurrentItem : $"{_last.CurrentItem} › {_last.CurrentFile}";

    public void Update(CopyProgress progress)
    {
        _last = progress;
        TaskbarProgress.Set(progress.Fraction);
        RaiseAll();
    }

    public void Reset(string title)
    {
        _last = null;
        Title = title;
        RaiseAll();
    }
}

/// <summary>One line in a result list (skipped file, error, restored folder…).</summary>
public sealed record ResultLine(string Primary, string Secondary);

public static class Reasons
{
    public static string Localize(string reason) => reason switch
    {
        FileScanner.ReasonLink => Loc.Instance["Skip_link"],
        BackupEngine.ReasonFat32 => Loc.Instance["Skip_fat32"],
        "checksum" => Loc.Instance["Skip_checksum"],
        _ when reason.StartsWith(FileScanner.ReasonAccess, StringComparison.Ordinal) => Loc.Instance["Skip_access"],
        _ => reason,
    };

    public static ObservableCollection<ResultLine> ToLines(IEnumerable<SkippedEntry> entries, int max = 500) =>
        new(entries.Take(max).Select(e => new ResultLine(e.Path, Localize(e.Reason))));
}

public static class ProgramListText
{
    public static ProgramListLabels Labels()
    {
        var l = Loc.Instance;
        return new ProgramListLabels(l["PL_File"], l["PL_Title"], l["PL_Intro"], l["PL_Manual"], l["PL_Winget"],
            l["PL_All"], l["PL_Name"], l["PL_Version"], l["PL_Publisher"], l["PL_Website"]);
    }
}

public static class KnownFolderNames
{
    public static string Name(KnownFolderId id) => Loc.Instance["KF_" + id];

    public static string Glyph(KnownFolderId? id) => id switch
    {
        KnownFolderId.Desktop => "",
        KnownFolderId.Documents => "",
        KnownFolderId.Downloads => "",
        KnownFolderId.Pictures => "",
        KnownFolderId.Music => "",
        KnownFolderId.Videos => "",
        KnownFolderId.ProgramFiles or KnownFolderId.ProgramFilesX86 => "",
        KnownFolderId.UserProfile => "",
        _ => "",
    };
}
