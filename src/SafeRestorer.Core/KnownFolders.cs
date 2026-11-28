using System.Runtime.InteropServices;

namespace SafeRestorer.Core;

/// <summary>Windows folders whose location can differ between installs (other user name, OneDrive, moved Desktop).</summary>
public enum KnownFolderId
{
    UserProfile,
    Desktop,
    Documents,
    Downloads,
    Pictures,
    Music,
    Videos,
    RoamingAppData,
    LocalAppData,
    ProgramFiles,
    ProgramFilesX86,
    ProgramData,
}

public interface IKnownFolderProvider
{
    /// <summary>Returns the current path of a known folder, or null when it does not exist on this system.</summary>
    string? GetPath(KnownFolderId id);
}

/// <summary>Reads known folder locations from Windows (respects redirection, e.g. Desktop inside OneDrive).</summary>
public sealed class WindowsKnownFolderProvider : IKnownFolderProvider
{
    private static readonly Dictionary<KnownFolderId, Guid> Guids = new()
    {
        [KnownFolderId.UserProfile] = new("5E6C858F-0E22-4760-9AFE-EA3317B67173"),
        [KnownFolderId.Desktop] = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"),
        [KnownFolderId.Documents] = new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
        [KnownFolderId.Downloads] = new("374DE290-123F-4565-9164-39C4925E467B"),
        [KnownFolderId.Pictures] = new("33E28130-4E1E-4676-835A-98395C3BC3BB"),
        [KnownFolderId.Music] = new("4BD8D571-6D19-48D3-BE97-422220080E43"),
        [KnownFolderId.Videos] = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC"),
        [KnownFolderId.RoamingAppData] = new("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D"),
        [KnownFolderId.LocalAppData] = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091"),
        [KnownFolderId.ProgramFiles] = new("905E63B6-C1BF-494E-B29C-65B732D3D21A"),
        [KnownFolderId.ProgramFilesX86] = new("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E"),
        [KnownFolderId.ProgramData] = new("62AB5D82-FDC1-4DC3-A9DD-070D1D495D97"),
    };

    public string? GetPath(KnownFolderId id)
    {
        if (!Guids.TryGetValue(id, out var guid)) return null;
        var hr = SHGetKnownFolderPath(guid, 0, IntPtr.Zero, out var pathPtr);
        try
        {
            if (hr != 0 || pathPtr == IntPtr.Zero) return null;
            var path = Marshal.PtrToStringUni(pathPtr);
            return string.IsNullOrWhiteSpace(path) ? null : PathUtil.Normalize(path);
        }
        finally
        {
            if (pathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPtr);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
}

/// <summary>Finds which known folder an absolute path lives in.</summary>
public static class KnownFolderMatcher
{
    public static (KnownFolderId Id, string RelativePath)? Match(string path, IKnownFolderProvider provider)
    {
        var normalized = PathUtil.Normalize(path);
        (KnownFolderId Id, string Base)? best = null;

        foreach (var id in Enum.GetValues<KnownFolderId>())
        {
            var basePath = provider.GetPath(id);
            if (basePath is null || !PathUtil.IsSameOrInside(normalized, basePath)) continue;
            // The most specific folder wins: Desktop beats UserProfile.
            if (best is null || basePath.Length > best.Value.Base.Length) best = (id, basePath);
        }

        if (best is null) return null;
        var relative = PathUtil.IsSame(normalized, best.Value.Base)
            ? ""
            : Path.GetRelativePath(best.Value.Base, normalized);
        return (best.Value.Id, relative);
    }
}
