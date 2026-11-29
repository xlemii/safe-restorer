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

    /// <summary>Estimated time left, or null while the speed is not known yet.</summary>
    public TimeSpan? Remaining =>
        BytesPerSecond > 1 && CopiedBytes > 0 && TotalBytes > CopiedBytes
            ? TimeSpan.FromSeconds(Math.Min((TotalBytes - CopiedBytes) / BytesPerSecond, TimeSpan.FromDays(7).TotalSeconds))
            : null;
}

/// <summary>Collects progress from the copy loop and reports it at most ~10 times per second.</summary>
internal sealed class ProgressTracker(IProgress<CopyProgress>? sink, long totalBytes, int totalFiles)
{
    /// <summary>Weight of the newest speed sample; lower = smoother but slower to react.</summary>
    private const double Smoothing = 0.15;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _lastReportTicks = -1;
    private long _copiedBytes;
    private int _processedFiles;
    private string _item = "";
    private string _file = "";

    // Speed is measured between reports and smoothed, so slow phases (e.g. the winget export) do not
    // drag the estimate down for the rest of the copy.
    private long _speedSampleBytes;
    private double _speedSampleSeconds;
    private double _speed;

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
        UpdateSpeed(_clock.Elapsed.TotalSeconds);
        sink.Report(new CopyProgress(_copiedBytes, totalBytes, _processedFiles, totalFiles, _item, _file, _speed));
    }

    private void UpdateSpeed(double seconds)
    {
        var deltaSeconds = seconds - _speedSampleSeconds;
        if (deltaSeconds < 0.25) return;
        var sample = (_copiedBytes - _speedSampleBytes) / deltaSeconds;
        _speed = _speed <= 0 ? sample : Smoothing * sample + (1 - Smoothing) * _speed;
        _speedSampleBytes = _copiedBytes;
        _speedSampleSeconds = seconds;
    }
}
