using System.Net.Http.Headers;
using System.Text.Json;

namespace SafeRestorer.Core;

public sealed record LatestRelease(Version Version, string Tag, string Url);

/// <summary>
/// Asks GitHub for the newest release. Only runs when the user clicks "Check for updates"; sends nothing
/// but a generic app name and version in the User-Agent header (required by the GitHub API).
/// </summary>
public static class UpdateChecker
{
    public const string LatestReleaseApi = "https://api.github.com/repos/xlemii/safe-restorer/releases/latest";

    public static async Task<LatestRelease?> GetLatestAsync(string appVersion, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SafeRestorer", appVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        var json = await http.GetStringAsync(LatestReleaseApi, ct);
        return Parse(json);
    }

    /// <summary>Reads tag_name and html_url from the GitHub "latest release" response.</summary>
    public static LatestRelease? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var tag = doc.RootElement.GetProperty("tag_name").GetString();
            var url = doc.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            return tag is not null && ParseVersion(tag) is { } version && url is not null
                ? new LatestRelease(version, tag, url)
                : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>"v1.5.0" / "1.5" → Version; null when it is not a version.</summary>
    public static Version? ParseVersion(string text)
    {
        var trimmed = text.Trim().TrimStart('v', 'V');
        var dash = trimmed.IndexOfAny(['-', '+']); // ignore "-beta" style suffixes
        if (dash >= 0) trimmed = trimmed[..dash];
        return Version.TryParse(trimmed, out var v) ? Normalize(v) : null;
    }

    public static bool IsNewer(LatestRelease release, string currentVersion) =>
        ParseVersion(currentVersion) is { } current && release.Version > current;

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
