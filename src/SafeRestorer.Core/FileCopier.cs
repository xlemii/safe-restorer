using System.Security.Cryptography;

namespace SafeRestorer.Core;

/// <summary>
/// Copies one file with byte-level progress, cancellation and a size check afterwards. With
/// <c>verify</c> the copy is also read back and its SHA-256 compared with the source.
/// </summary>
internal static class FileCopier
{
    private const int BufferSize = 1 << 20; // 1 MB
    internal const string PartialSuffix = ".srpart";

    public const string ReasonChecksum = "checksum";

    public static async Task CopyAsync(string source, string destination, Action<long> onBytes, CancellationToken ct,
        bool verify = false)
    {
        var sourceInfo = new FileInfo(source);
        var temp = destination + PartialSuffix;
        long written = 0;

        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read,
                             FileShare.ReadWrite | FileShare.Delete, BufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize,
                             FileOptions.Asynchronous | (verify ? FileOptions.WriteThrough : FileOptions.None)))
            using (var sourceHash = verify ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null)
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    sourceHash?.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    written += read;
                    onBytes(read);
                }
                await output.FlushAsync(ct);

                if (sourceHash is not null)
                {
                    output.Close();
                    var expected = sourceHash.GetHashAndReset();
                    var actual = await HashFileAsync(temp, ct);
                    if (!CryptographicOperations.FixedTimeEquals(expected, actual))
                        throw new IOException(ReasonChecksum);
                }
            }

            if (new FileInfo(temp).Length != written || written != sourceInfo.Length)
                throw new IOException("Size check failed after copying.");

            if (File.Exists(destination))
                File.SetAttributes(destination, FileAttributes.Normal);
            File.Move(temp, destination, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            // Undo the progress of the failed file so the totals stay honest.
            if (written > 0) onBytes(-written);
            throw;
        }

        // Keep the original dates and plain attributes (read-only, hidden…).
        File.SetCreationTimeUtc(destination, sourceInfo.CreationTimeUtc);
        File.SetLastWriteTimeUtc(destination, sourceInfo.LastWriteTimeUtc);
        const FileAttributes keep = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive;
        var attributes = sourceInfo.Attributes & keep;
        File.SetAttributes(destination, attributes == 0 ? FileAttributes.Normal : attributes);
    }

    internal static async Task<byte[]> HashFileAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await SHA256.HashDataAsync(stream, ct);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best effort: a leftover .srpart file is harmless.
        }
    }
}
