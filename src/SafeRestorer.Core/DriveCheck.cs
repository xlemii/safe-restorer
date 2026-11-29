namespace SafeRestorer.Core;

/// <summary>The drive with the backup (or the restore target) disappeared, e.g. the USB drive was unplugged.</summary>
public sealed class DriveLostException(string path)
    : IOException($"The drive with \"{path}\" is no longer available.")
{
    public string LostPath { get; } = path;
}

public static class DriveCheck
{
    /// <summary>True while the drive of <paramref name="path"/> is connected and the folder still exists.</summary>
    public static bool IsAvailable(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            return !string.IsNullOrEmpty(root) && Directory.Exists(root) && Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>True when the error is a real file error, not a lost drive (that one stops the whole operation).</summary>
    internal static bool IsFileError(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException && ex is not DriveLostException);
}
