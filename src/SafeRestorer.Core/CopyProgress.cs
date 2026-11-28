using System.Diagnostics;

namespace SafeRestorer.Core;

public sealed record CopyProgress(
    long CopiedBytes,
    long TotalBytes,
    int ProcessedFiles,
    int TotalFiles,
    string CurrentItem,
    string CurrentFile,
    double BytesPerSecond)
{
    public double Fraction => TotalBytes > 0 ? Math.Clamp((double)CopiedBytes / TotalBytes, 0, 1)
        : TotalFiles > 0 ? (double)ProcessedFiles / TotalFiles : 0;
}

/// <summary>Collects progress from the copy loop and reports it at most ~10 times per second.</summary>
internal sealed class ProgressTracker(IProgress<CopyProgress>? sink, long totalBytes, int totalFiles)
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _lastReportTicks = -1;
    private long _copiedBytes;
    private int _processedFiles;
    private string _item = "";
    private string _file = "";

    public void SetItem(string item) => _item = item;

    public void StartFile(string file)
    {
        _file = file;
        Report();
    }

    public void AddBytes(long bytes)
    {
        _copiedBytes += bytes;
        Report();
    }

    public void FileDone(long skippedBytes = 0)
    {
        _copiedBytes += skippedBytes;
        _processedFiles++;
        Report();
    }

    public void Finish() => Report(force: true);

    private void Report(bool force = false)
    {
        if (sink is null) return;
        var now = _clock.ElapsedMilliseconds;
        if (!force && _lastReportTicks >= 0 && now - _lastReportTicks < 100) return;
        _lastReportTicks = now;
        var seconds = Math.Max(_clock.Elapsed.TotalSeconds, 0.001);
        sink.Report(new CopyProgress(_copiedBytes, totalBytes, _processedFiles, totalFiles, _item, _file,
            _copiedBytes / seconds));
    }
}
