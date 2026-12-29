using System.Net.Http;
using System.Text.Json;

namespace UltimateLogViewer.Services;

public sealed record UpdateCheckResult(bool UpdateAvailable, string CurrentVersion, string LatestVersion, string ReleaseUrl);

/// <summary>
/// Reads the latest GitHub release. It runs only when the user clicks
/// "Check for updates" in the About dialog.
/// </summary>
public static class UpdateChecker
{
    public const string RepositoryUrl = "https://github.com/leckminartor/ultimate-log-viewer";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/leckminartor/ultimate-log-viewer/releases/latest";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
        request.Headers.UserAgent.ParseAdd("UltimateLogViewer/" + currentVersion);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        JsonElement root = document.RootElement;
        string tag = root.TryGetProperty("tag_name", out JsonElement tagElement) && tagElement.ValueKind == JsonValueKind.String
            ? tagElement.GetString() ?? string.Empty
            : string.Empty;
        string releaseUrl = root.TryGetProperty("html_url", out JsonElement urlElement) && urlElement.ValueKind == JsonValueKind.String
            ? urlElement.GetString() ?? string.Empty
            : string.Empty;
        string latest = NormalizeVersion(tag);
        if (latest.Length == 0)
        {
            throw new InvalidDataException("The latest release has no version tag.");
        }

        if (releaseUrl.Length == 0)
        {
            releaseUrl = RepositoryUrl + "/releases/latest";
        }

        return new UpdateCheckResult(IsNewerVersion(currentVersion, latest), currentVersion, latest, releaseUrl);
    }

    public static string NormalizeVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return string.Empty;
        }

        string value = tag.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            value = value.Substring(1);
        }

        int cut = value.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0)
        {
            value = value.Substring(0, cut);
        }

        return ParseVersion(value) is null ? string.Empty : value;
    }

    public static bool IsNewerVersion(string currentVersion, string candidateVersion)
    {
        Version? current = ParseVersion(currentVersion.Trim().TrimStart('v', 'V'));
        Version? candidate = ParseVersion(candidateVersion.Trim().TrimStart('v', 'V'));
        if (current is null || candidate is null)
        {
            return false;
        }

        return Compare(candidate, current) > 0;
    }

    private static int Compare(Version left, Version right)
    {
        int result = left.Major.CompareTo(right.Major);
        if (result != 0)
        {
            return result;
        }

        result = left.Minor.CompareTo(right.Minor);
        if (result != 0)
        {
            return result;
        }

        result = Math.Max(0, left.Build).CompareTo(Math.Max(0, right.Build));
        if (result != 0)
        {
            return result;
        }

        return Math.Max(0, left.Revision).CompareTo(Math.Max(0, right.Revision));
    }

    private static Version? ParseVersion(string text)
    {
        if (!Version.TryParse(text, out Version? version))
        {
            return null;
        }

        return version.Major < 0 || version.Minor < 0 || version.Build > 99999 || version.Revision > 99999 ? null : version;
    }
}
