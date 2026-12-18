using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NotchFlow.Infrastructure.Updates;

public sealed record ReleaseInfo(SemanticVersion Version, string Tag, Uri PageUrl, Uri? InstallerUrl, Uri? ChecksumUrl, bool IsPrerelease);

/// <summary>
/// Checks GitHub Releases for a newer version. Opt-in only (see PrivacySettings.CheckForUpdates).
/// It never downloads or runs anything: it reports a release page the user can open.
/// Only HTTPS URLs on github.com are accepted from the response.
/// </summary>
public sealed class UpdateChecker(HttpClient http, string owner, string repository, ILogger<UpdateChecker>? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger<UpdateChecker>.Instance;

    public async Task<ReleaseInfo?> FindNewerAsync(SemanticVersion current, bool includePrereleases, CancellationToken ct)
    {
        var url = new Uri($"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}/releases?per_page=10");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd($"NotchFlow/{current}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Update check returned {Status}", (int)response.StatusCode);
                return null;
            }
            var releases = await response.Content.ReadFromJsonAsync<List<GitHubRelease>>(ct).ConfigureAwait(false) ?? [];
            return Pick(releases, current, includePrereleases);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _logger.LogInformation("Update check failed: {Message}", ex.Message);
            return null;
        }
    }

    internal static ReleaseInfo? Pick(IEnumerable<GitHubRelease> releases, SemanticVersion current, bool includePrereleases)
    {
        ReleaseInfo? best = null;
        foreach (var r in releases)
        {
            if (r.Draft || (r.Prerelease && !includePrereleases) || !SemanticVersion.TryParse(r.TagName?.TrimStart('v', 'V'), out var v))
            {
                continue;
            }
            if (v.CompareTo(current) <= 0 || (best is not null && v.CompareTo(best.Version) <= 0))
            {
                continue;
            }
            if (!IsTrusted(r.HtmlUrl, out var page))
            {
                continue;
            }

            Uri? installer = null, checksum = null;
            foreach (var asset in r.Assets ?? [])
            {
                if (!IsTrusted(asset.BrowserDownloadUrl, out var assetUrl))
                {
                    continue;
                }
                if (asset.Name?.EndsWith("-setup-x64.exe", StringComparison.OrdinalIgnoreCase) == true)
                {
                    installer = assetUrl;
                }
                else if (asset.Name?.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) == true)
                {
                    checksum = assetUrl;
                }
            }
            best = new ReleaseInfo(v, r.TagName!, page, installer, checksum, r.Prerelease);
        }
        return best;
    }

    private static bool IsTrusted(string? url, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }
        if (parsed.Host is not ("github.com" or "objects.githubusercontent.com" or "release-assets.githubusercontent.com"))
        {
            return false;
        }
        uri = parsed;
        return true;
    }

    internal sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; set; }
        [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("assets")] public List<GitHubAsset>? Assets { get; set; }
    }

    internal sealed class GitHubAsset
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; set; }
    }
}
