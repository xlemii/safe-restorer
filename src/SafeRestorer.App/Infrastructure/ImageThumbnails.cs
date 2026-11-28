using System.IO;
using System.Windows.Media.Imaging;

namespace SafeRestorer.App.Infrastructure;

public sealed record ImagePreview(BitmapSource Image, int PixelWidth, int PixelHeight);

/// <summary>
/// Loads small, downscaled previews of image files in the background. Files are only read, opened with
/// sharing so other programs are not blocked, and closed right after decoding.
/// </summary>
public static class ImageThumbnails
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".gif", ".bmp", ".dib", ".ico", ".tif", ".tiff", ".webp", ".jxr", ".wdp",
    };

    /// <summary>Very large files (e.g. huge TIFF scans) are skipped to keep the UI light.</summary>
    private const long MaxFileSize = 60L * 1024 * 1024;

    /// <summary>At most two images are decoded at the same time.</summary>
    private static readonly SemaphoreSlim Gate = new(2);

    public static bool IsImage(string path, long length) =>
        length > 0 && length <= MaxFileSize && Extensions.Contains(Path.GetExtension(path));

    /// <summary>Decodes the image so that its longer side is <paramref name="maxSide"/> pixels. Null when it fails.</summary>
    public static async Task<ImagePreview?> LoadAsync(string path, int maxSide)
    {
        await Gate.WaitAsync();
        try
        {
            return await Task.Run(() => Load(path, maxSide));
        }
        finally
        {
            Gate.Release();
        }
    }

    private static ImagePreview? Load(string path, int maxSide)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            // Read only the header first to learn the real size.
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            int width = frame.PixelWidth, height = frame.PixelHeight;
            if (width <= 0 || height <= 0) return null;

            stream.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad; // decode now, so the file can be closed
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.StreamSource = stream;
            if (width >= height) bitmap.DecodePixelWidth = Math.Min(maxSide, width);
            else bitmap.DecodePixelHeight = Math.Min(maxSide, height);
            bitmap.EndInit();
            bitmap.Freeze(); // usable from the UI thread
            return new ImagePreview(bitmap, width, height);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException
                                       or ArgumentException or InvalidOperationException or OverflowException
                                       or System.Runtime.InteropServices.COMException)
        {
            return null; // Not a readable image: the row keeps its format badge.
        }
    }
}
