using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace BatteryDisplay;

internal sealed record UpdateResult(bool Success, bool Available, string Message, string? LatestVersion = null,
    Uri? ReleasePage = null, Uri? Download = null, string? Sha256 = null, long Size = 0,
    Uri? AppDownload = null, string? AppSha256 = null, long AppSize = 0,
    Uri? ManifestDownload = null, string? ManifestSha256 = null, long ManifestSize = 0);

internal static class UpdateService
{
    public const string Repository = "https://github.com/echoinzephyr/PeriRing";
    private static readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(12) };
    public static Version CurrentVersion => Normalize(typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 1, 0));
    public static string CurrentLabel => CurrentVersion.ToString(3);

    public static async Task<UpdateResult> CheckAsync(CancellationToken token, HttpClient? transport = null, Version? current = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var http = transport ?? client;
            var currentVersion = current ?? CurrentVersion;
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/echoinzephyr/PeriRing/releases/latest");
            request.Headers.UserAgent.ParseAdd($"PeriRing/{CurrentLabel}");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound) return new(true, false, "暂时没有已发布的版本。");
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                var fallback = await CheckViaWebFallbackAsync(http, currentVersion, timeout.Token);
                if (fallback is not null) return fallback;
                return new(false, false, "检查过于频繁或 GitHub 暂不可用，请稍后重试。", ReleasePage: new(Repository + "/releases"));
            }
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(1024 * 1024, timeout.Token);
            string json = await response.Content.ReadAsStringAsync(timeout.Token);
            return Parse(json, currentVersion);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return new(false, false, "连接 GitHub 超时，请稍后重试。", ReleasePage: new(Repository + "/releases")); }
        catch (HttpRequestException)
        { return new(false, false, "无法连接 GitHub，请检查网络后重试。", ReleasePage: new(Repository + "/releases")); }
        catch (JsonException)
        { return new(false, false, "版本信息暂时无法读取，请稍后重试。", ReleasePage: new(Repository + "/releases")); }
    }

    internal static UpdateResult Parse(string json, Version current)
    {
        using var document = JsonDocument.Parse(json);
        var release = document.RootElement;
        if (release.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid release");
        if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True
            || release.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True)
            return new(true, false, "暂时没有可用的正式更新。");
        string? tag = release.TryGetProperty("tag_name", out var tagValue) && tagValue.ValueKind == JsonValueKind.String ? tagValue.GetString() : null;
        if (!TryVersion(tag, out var latest)) return new(false, false, "发布版本号无法识别，请查看发布页面。", ReleasePage: new(Repository + "/releases"));
        string label = latest.ToString(3);
        Uri page = new(Repository + "/releases");
        if (release.TryGetProperty("html_url", out var html) && html.ValueKind == JsonValueKind.String
            && SafeLink(html.GetString(), "/releases/tag/") is Uri releasePage) page = releasePage;
        Uri? download = null, appDownload = null, manifestDownload = null;
        string? sha256 = null, appSha256 = null, manifestSha256 = null;
        long size = 0, appSize = 0, manifestSize = 0;
        string fullName = $"PeriRing-v{label}-win-x64.zip";
        string appName = $"PeriRing-v{label}-app-win-x64.zip";
        string manifestName = $"PeriRing-v{label}-manifest.json";
        string downloadPrefix = $"/releases/download/{Uri.EscapeDataString(tag!)}/";
        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object) continue;
                if (!asset.TryGetProperty("name", out var nameProp) || nameProp.ValueKind != JsonValueKind.String
                    || !asset.TryGetProperty("browser_download_url", out var urlProp) || urlProp.ValueKind != JsonValueKind.String) continue;
                string assetName = nameProp.GetString()!;
                var assetUrl = SafeLink(urlProp.GetString(), downloadPrefix);
                if (assetUrl is null) continue;
                string? assetSha = asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String
                    && digest.GetString() is string hash && hash.StartsWith("sha256:") && hash.Length == 71
                    && hash[7..].All(Uri.IsHexDigit) ? hash[7..].ToLowerInvariant() : null;
                long assetBytes = asset.TryGetProperty("size", out var bytes) && bytes.ValueKind == JsonValueKind.Number
                    && bytes.TryGetInt64(out long length) ? length : 0;
                if (assetName == fullName) { download = assetUrl; sha256 = assetSha; size = assetBytes; }
                else if (assetName == appName) { appDownload = assetUrl; appSha256 = assetSha; appSize = assetBytes; }
                else if (assetName == manifestName) { manifestDownload = assetUrl; manifestSha256 = assetSha; manifestSize = assetBytes; }
            }
        bool available = latest > Normalize(current);
        return new(true, available, available ? $"发现新版本 v{label}" : "当前已是最新版本。", label, page,
            download, sha256, size, appDownload, appSha256, appSize, manifestDownload, manifestSha256, manifestSize);
    }

    // Public web fallback avoids GitHub's 60 req/hr unauthenticated API limit on shared proxy IPs.
    private static async Task<UpdateResult?> CheckViaWebFallbackAsync(HttpClient http, Version current, CancellationToken token)
    {
        try
        {
            using var latestReq = new HttpRequestMessage(HttpMethod.Get, $"{Repository}/releases/latest");
            latestReq.Headers.UserAgent.ParseAdd($"PeriRing/{CurrentLabel}");
            using var latestRes = await http.SendAsync(latestReq, HttpCompletionOption.ResponseHeadersRead, token);
            Uri? resolved = latestRes.Headers.Location is { } loc
                ? (loc.IsAbsoluteUri ? loc : new Uri(new Uri(Repository), loc))
                : latestRes.RequestMessage?.RequestUri;
            if (SafeLink(resolved?.AbsoluteUri, "/releases/tag/") is not Uri releasePage) return null;
            int idx = releasePage.AbsolutePath.IndexOf("/releases/tag/", StringComparison.Ordinal);
            string tag = Uri.UnescapeDataString(releasePage.AbsolutePath[(idx + "/releases/tag/".Length)..]).Trim('/');
            if (tag.Contains('/') || !TryVersion(tag, out var latest)) return null;
            string label = latest.ToString(3);
            bool available = latest > Normalize(current);
            if (!available) return new(true, false, "当前已是最新版本。", label, releasePage);

            string assetName = $"PeriRing-v{label}-win-x64.zip";
            string appName = $"PeriRing-v{label}-app-win-x64.zip";
            string manifestName = $"PeriRing-v{label}-manifest.json";
            string prefix = $"/releases/download/v{label}/";
            var download = SafeLink($"{Repository}{prefix}{assetName}", prefix);
            var appDownload = SafeLink($"{Repository}{prefix}{appName}", prefix);
            var manifestDownload = SafeLink($"{Repository}{prefix}{manifestName}", prefix);
            var shaUri = SafeLink($"{Repository}{prefix}PeriRing-v{label}-SHA256.txt", prefix);
            string? sha256 = null, appSha256 = null, manifestSha256 = null;
            long size = 0, appSize = 0, manifestSize = 0;
            if (shaUri is not null)
            {
                using var shaReq = new HttpRequestMessage(HttpMethod.Get, shaUri);
                shaReq.Headers.UserAgent.ParseAdd($"PeriRing/{CurrentLabel}");
                using var shaRes = await http.SendAsync(shaReq, HttpCompletionOption.ResponseHeadersRead, token);
                if (shaRes.IsSuccessStatusCode)
                {
                    await shaRes.Content.LoadIntoBufferAsync(8 * 1024, token);
                    string shaText = await shaRes.Content.ReadAsStringAsync(token);
                    sha256 = ParseSha256File(shaText, assetName);
                    appSha256 = ParseSha256File(shaText, appName);
                    manifestSha256 = ParseSha256File(shaText, manifestName);
                }
            }
            async Task<long> ProbeSizeAsync(Uri? uri, long max)
            {
                if (uri is null) return 0;
                using var headReq = new HttpRequestMessage(HttpMethod.Head, uri);
                headReq.Headers.UserAgent.ParseAdd($"PeriRing/{CurrentLabel}");
                using var headRes = await http.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, token);
                return headRes.IsSuccessStatusCode && headRes.Content.Headers.ContentLength is > 0 and <= AutoUpdate.MaximumDownload and var len && len <= max ? len : 0;
            }
            if (sha256 is not null) size = await ProbeSizeAsync(download, AutoUpdate.MaximumDownload);
            if (appSha256 is not null && manifestSha256 is not null)
            {
                appSize = await ProbeSizeAsync(appDownload, AutoUpdate.MaximumDownload);
                manifestSize = await ProbeSizeAsync(manifestDownload, AutoUpdate.MaximumManifestBytes);
            }
            return new(true, true, $"发现新版本 v{label}", label, releasePage,
                download, sha256, size, appDownload, appSha256, appSize, manifestDownload, manifestSha256, manifestSize);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static string? ParseSha256File(string? text, string expectedFile)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (string rawLine in text.Split('\n'))
        {
            var parts = rawLine.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0].Length != 64 || !parts[0].All(Uri.IsHexDigit)) continue;
            string file = parts[^1].TrimStart('*');
            if (string.Equals(file, expectedFile, StringComparison.OrdinalIgnoreCase))
                return parts[0].ToLowerInvariant();
        }
        return null;
    }
    internal static bool TryVersion(string? text, out Version version)
    {
        version = new(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        string value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V')) value = value[1..];
        if (!Version.TryParse(value, out var parsed) || parsed.Build < 0) return false;
        version = Normalize(parsed);
        return true;
    }
    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    private static Uri? SafeLink(string? text, string suffix) => Uri.TryCreate(text, UriKind.Absolute, out var uri)
        && uri.Scheme == "https" && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && uri.UserInfo.Length == 0 && uri.IsDefaultPort
        && uri.AbsolutePath.StartsWith("/echoinzephyr/PeriRing" + suffix, StringComparison.Ordinal) ? uri : null;
}
