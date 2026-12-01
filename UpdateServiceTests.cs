using System.Net;
using System.Net.Http;

namespace BatteryDisplay;

internal static class UpdateServiceTests
{
    public static int Run(List<string> failures)
    {
        int count = 0;
        void Check(bool condition, string name) { count++; if (!condition) failures.Add(name); }
        const string newer = """
            {"tag_name":"v0.2.0","draft":false,"prerelease":false,
             "html_url":"https://github.com/Wujilun06/PeriPulse/releases/tag/v0.2.0",
             "assets":[{"name":"PeriRing-v0.2.0-win-x64.zip","browser_download_url":"https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-win-x64.zip"}]}
            """;
        Check(UpdateService.Parse(newer, new(0, 1, 0)).Available, "Update checker detects newer release");
        Check(!UpdateService.Parse(newer, new(0, 2, 0, 0)).Available, "Three/four-part equal versions compare equally");
        Check(!UpdateService.Parse(newer, new(0, 3, 0)).Available, "Update checker never offers a downgrade");
        Check(UpdateService.Parse(newer, new(0, 1, 0)).Download?.Host == "github.com", "Update selects Windows x64 release asset");
        var verified = newer.Replace("\"name\":\"PeriRing", "\"size\":123,\"digest\":\"sha256:" + new string('a', 64) + "\",\"name\":\"PeriRing");
        Check(UpdateService.Parse(verified, new(0, 1, 0)) is { Size: 123, Sha256.Length: 64 }, "Release digest and size are captured");
        Check(UpdateService.Parse(verified.Replace("sha256:", "invalid:"), new(0, 1, 0)).Sha256 is null, "Invalid digest cannot authorize installation");
        Check(UpdateService.Parse(newer.Replace("/download/v0.2.0/", "/download/v0.1.0/"), new(0, 1, 0)).Download is null, "Asset URL must match the release tag");
        Check(UpdateService.Parse(newer.Replace("https://github.com/", "https://example.org/"), new(0, 1, 0)).Download is null,
            "External download URL is rejected");
        Check(UpdateService.Parse(newer.Replace("Wujilun06/PeriPulse", "echoinzephyr/PeriRing"), new(0, 1, 0)).Download is null,
            "An upstream PeriRing asset cannot replace the downstream app");
        Check(!UpdateService.Parse(newer.Replace("\"draft\":false", "\"draft\":true"), new(0, 1, 0)).Available, "Draft release is not an update");
        Check(!UpdateService.Parse(newer.Replace("\"prerelease\":false", "\"prerelease\":true"), new(0, 1, 0)).Available, "Prerelease is not a stable update");
        Check(!UpdateService.Parse(newer.Replace("\"v0.2.0\"", "\"latest\""), new(0, 1, 0)).Success, "Malformed version gives a useful error");
        Check(UpdateService.TryVersion("v0.10.0", out var version) && version > new Version(0, 2, 0), "Version comparison is numeric");
        using var notFound = new HttpClient(new StubHandler(_ => new(HttpStatusCode.NotFound)));
        Check(UpdateService.CheckAsync(CancellationToken.None, notFound).GetAwaiter().GetResult() is { Success: true, Available: false }, "No release yet is handled");
        using var limited = new HttpClient(new StubHandler(_ => new(HttpStatusCode.Forbidden)));
        Check(!UpdateService.CheckAsync(CancellationToken.None, limited).GetAwaiter().GetResult().Success, "API rate limit is handled");
        using var offline = new HttpClient(new StubHandler(_ => throw new HttpRequestException("offline")));
        Check(!UpdateService.CheckAsync(CancellationToken.None, offline).GetAwaiter().GetResult().Success, "Offline update check does not crash");
        using var malformed = new HttpClient(new StubHandler(_ => new(HttpStatusCode.OK) { Content = new StringContent("not json") }));
        Check(!UpdateService.CheckAsync(CancellationToken.None, malformed).GetAwaiter().GetResult().Success, "Broken API payload does not crash");
        bool correctRequest = false;
        using var ok = new HttpClient(new StubHandler(request =>
        {
            correctRequest = request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == "https://api.github.com/repos/Wujilun06/PeriPulse/releases/latest"
                && request.Headers.UserAgent.ToString().StartsWith("PeriRing/") && request.Headers.Authorization is null;
            return new(HttpStatusCode.OK) { Content = new StringContent(newer) };
        }));
        Check(UpdateService.CheckAsync(CancellationToken.None, ok, new(0, 1, 0)).GetAwaiter().GetResult().Available && correctRequest,
            "Update request uses public release API without personal credentials");
        string appHash = new string('c', 64);
        string manifestHash = new string('d', 64);
        string withDelta = $$"""
            {"tag_name":"v0.2.0","draft":false,"prerelease":false,
             "html_url":"https://github.com/Wujilun06/PeriPulse/releases/tag/v0.2.0",
             "assets":[
               {"name":"PeriRing-v0.2.0-win-x64.zip","size":10000,"digest":"sha256:{{new string('a', 64)}}","browser_download_url":"https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-win-x64.zip"},
               {"name":"PeriRing-v0.2.0-app-win-x64.zip","size":500,"digest":"sha256:{{appHash}}","browser_download_url":"https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-app-win-x64.zip"},
               {"name":"PeriRing-v0.2.0-manifest.json","size":200,"digest":"sha256:{{manifestHash}}","browser_download_url":"https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-manifest.json"}
             ]}
            """;
        Check(UpdateService.Parse(withDelta, new(0, 1, 0)) is { Size: 10000, AppSize: 500, ManifestSize: 200 } deltaParsed
            && deltaParsed.AppSha256 == appHash && deltaParsed.ManifestSha256 == manifestHash,
            "Release parser captures delta app patch and manifest assets with verified digests");
        string fallbackHash = new string('b', 64);
        using var fallbackClient = new HttpClient(new StubHandler(request =>
        {
            string uri = request.RequestUri?.AbsoluteUri ?? "";
            if (uri.StartsWith("https://api.github.com/", StringComparison.Ordinal))
                return new(HttpStatusCode.Forbidden);
            if (uri == "https://github.com/Wujilun06/PeriPulse/releases/latest")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://github.com/Wujilun06/PeriPulse/releases/tag/v0.2.0");
                return redirect;
            }
            if (uri == "https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-SHA256.txt")
                return new(HttpStatusCode.OK) { Content = new StringContent($"{fallbackHash}  PeriRing-v0.2.0-win-x64.zip\n{appHash}  PeriRing-v0.2.0-app-win-x64.zip\n{manifestHash}  PeriRing-v0.2.0-manifest.json\n") };
            if (request.Method == HttpMethod.Head && uri == "https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-win-x64.zip")
            {
                var head = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
                head.Content.Headers.ContentLength = 987654;
                return head;
            }
            if (request.Method == HttpMethod.Head && uri == "https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-app-win-x64.zip")
            {
                var head = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
                head.Content.Headers.ContentLength = 12345;
                return head;
            }
            if (request.Method == HttpMethod.Head && uri == "https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-manifest.json")
            {
                var head = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
                head.Content.Headers.ContentLength = 456;
                return head;
            }
            return new(HttpStatusCode.NotFound);
        }));
        var fallbackResult = UpdateService.CheckAsync(CancellationToken.None, fallbackClient, new(0, 1, 0)).GetAwaiter().GetResult();
        Check(fallbackResult is { Success: true, Available: true, LatestVersion: "0.2.0", Size: 987654, AppSize: 12345, ManifestSize: 456 }
            && fallbackResult.Sha256 == fallbackHash && fallbackResult.AppSha256 == appHash && fallbackResult.ManifestSha256 == manifestHash
            && fallbackResult.Download?.AbsoluteUri == "https://github.com/Wujilun06/PeriPulse/releases/download/v0.2.0/PeriRing-v0.2.0-win-x64.zip",
            "API rate limit falls back to public release redirect, SHA256 file and HEAD size");
        Check(UpdateService.ParseSha256File($"{fallbackHash}  other.zip", "PeriRing-v0.2.0-win-x64.zip") is null,
            "SHA256 fallback rejects mismatched asset filenames");
        return count;
    }
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(reply(request));
    }
}
