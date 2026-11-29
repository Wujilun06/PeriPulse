using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace BatteryDisplay;

internal sealed record UpdatePlan(int ParentId, string Target, string Stage, string Backup, string Health, string[] Files);

internal static class AutoUpdate
{
    internal static bool RecentFailure()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "data", "last-update.json");
            if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) <= DateTime.UtcNow.AddHours(-24)) return false;
            using var result = JsonDocument.Parse(File.ReadAllText(path));
            return result.RootElement.TryGetProperty("Success", out var success) && success.ValueKind == JsonValueKind.False;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }
    internal static bool IsOwnedUpdateWorkspace(string workspace, string? tempRoot = null)
    {
        try
        {
            string full = Path.GetFullPath(workspace).TrimEnd(Path.DirectorySeparatorChar);
            string root = Path.GetFullPath(tempRoot ?? Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            return string.Equals(Path.GetDirectoryName(full)?.TrimEnd(Path.DirectorySeparatorChar), root, StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(full).StartsWith("PeriRing-update-", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }

    internal static bool IsValidHealthPath(string candidate, string? tempRoot = null)
    {
        try
        {
            string full = Path.GetFullPath(candidate);
            string? parent = Path.GetDirectoryName(full);
            return parent is not null && IsOwnedUpdateWorkspace(parent, tempRoot)
                && string.Equals(Path.GetFileName(full), "healthy", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }

    internal const long MaximumDownload = 150 * 1024 * 1024;
    internal const long MaximumManifestBytes = 256 * 1024;
    internal sealed record DeltaManifest(string Version, string AppSha256, long AppSize, Dictionary<string, string> RuntimeFiles);

    internal static DeltaManifest? ParseManifest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string? version = root.TryGetProperty("Version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (string.IsNullOrWhiteSpace(version) || !root.TryGetProperty("App", out var app) || app.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("RuntimeFiles", out var runtime) || runtime.ValueKind != JsonValueKind.Object) return null;
            string? appSha = app.TryGetProperty("Sha256", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            long appSize = app.TryGetProperty("Size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out long len) ? len : 0;
            if (appSha is not { Length: 64 } || !appSha.All(Uri.IsHexDigit) || appSize is <= 0 or > MaximumDownload) return null;
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in runtime.EnumerateObject())
            {
                if (!ValidPath(prop.Name) || prop.Value.ValueKind != JsonValueKind.String) return null;
                string? hash = prop.Value.GetString();
                if (hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit)) return null;
                files[prop.Name.Replace('\\', '/')] = hash.ToLowerInvariant();
            }
            return files.Count > 0 ? new(version, appSha.ToLowerInvariant(), appSize, files) : null;
        }
        catch (JsonException) { return null; }
    }

    internal static async Task<bool> CanUseAppPatchAsync(string installDirectory, DeltaManifest manifest, CancellationToken token)
    {
        if (manifest.RuntimeFiles.Count == 0) return false;
        string root = Path.GetFullPath(installDirectory).TrimEnd(Path.DirectorySeparatorChar);
        foreach (var (relative, expectedHash) in manifest.RuntimeFiles)
        {
            token.ThrowIfCancellationRequested();
            if (!ValidPath(relative)) return false;
            string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return false;
            try
            {
                using var stream = File.OpenRead(full);
                string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
                if (!actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
        return true;
    }

    private static async Task DownloadVerifiedAsync(HttpClient http, Uri url, string destination, long expectedSize, string expectedSha256,
        string progressPrefix, IProgress<string> progress, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("PeriRing/" + UpdateService.CurrentLabel);
        using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token))
        {
            response.EnsureSuccessStatusCode();
            using var source = await response.Content.ReadAsStreamAsync(token);
            using var output = File.Create(destination);
            byte[] buffer = new byte[65536];
            long count = 0;
            int last = -1;
            int bytes;
            while ((bytes = await source.ReadAsync(buffer, token)) > 0)
            {
                count += bytes;
                if (count > expectedSize || count > MaximumDownload) throw new InvalidDataException("下载文件大小异常");
                await output.WriteAsync(buffer.AsMemory(0, bytes), token);
                int percent = (int)(count * 100 / expectedSize);
                if (percent / 5 != last) { last = percent / 5; progress.Report($"{progressPrefix}{percent}%"); }
            }
            if (count != expectedSize) throw new InvalidDataException("更新下载不完整");
        }
        progress.Report("正在校验更新包…");
        await VerifyHashAsync(destination, expectedSha256, token);
    }

    private static async Task<bool> TrySelectAppPatchAsync(HttpClient http, UpdateResult release, string installDirectory,
        IProgress<string> progress, CancellationToken token)
    {
        if (release.AppDownload is null || release.AppSha256 is not { Length: 64 } || release.AppSize is <= 0 or > MaximumDownload
            || release.ManifestDownload is null || release.ManifestSha256 is not { Length: 64 }) return false;
        var expectedApp = new Uri($"{UpdateService.Repository}/releases/download/v{release.LatestVersion}/PeriRing-v{release.LatestVersion}-app-win-x64.zip");
        var expectedManifest = new Uri($"{UpdateService.Repository}/releases/download/v{release.LatestVersion}/PeriRing-v{release.LatestVersion}-manifest.json");
        if (release.AppDownload != expectedApp || release.ManifestDownload != expectedManifest) return false;
        try
        {
            progress.Report("正在检查增量更新…");
            using var request = new HttpRequestMessage(HttpMethod.Get, release.ManifestDownload);
            request.Headers.UserAgent.ParseAdd("PeriRing/" + UpdateService.CurrentLabel);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode) return false;
            await response.Content.LoadIntoBufferAsync(MaximumManifestBytes, token);
            byte[] manifestBytes = await response.Content.ReadAsByteArrayAsync(token);
            if (manifestBytes.Length == 0 || manifestBytes.Length > MaximumManifestBytes) return false;
            string actualManifestSha = Convert.ToHexString(SHA256.HashData(manifestBytes));
            if (!actualManifestSha.Equals(release.ManifestSha256, StringComparison.OrdinalIgnoreCase)) return false;
            var manifest = ParseManifest(System.Text.Encoding.UTF8.GetString(manifestBytes));
            if (manifest is null || !string.Equals(manifest.Version, release.LatestVersion, StringComparison.Ordinal)
                || !manifest.AppSha256.Equals(release.AppSha256, StringComparison.OrdinalIgnoreCase)
                || manifest.AppSize != release.AppSize) return false;
            return await CanUseAppPatchAsync(installDirectory, manifest, token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException) { return false; }
    }
    internal static bool ValidPath(string name)
    {
        var parts = name.Replace('\\', '/').Split('/');
        return parts.Length > 0 && parts.All(p => p.Length > 0 && p is not "." and not ".."
            && !p.EndsWith('.') && !p.EndsWith(' ') && p.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            && !parts[0].Equals("data", StringComparison.OrdinalIgnoreCase)
            && !parts[0].StartsWith('.')
            && (Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".dll" or ".json" or ".pri" or ".xbf" or ".png" or ".ico" or ".md" or ".pdb" || name == "LICENSE");
    }
    internal static string[] Extract(string zip, string stage)
    {
        using var archive = ZipFile.OpenRead(zip);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        if (archive.Entries.Count > 4000) throw new InvalidDataException("更新包文件数量异常");
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            if (!ValidPath(entry.FullName) || !names.Add(entry.FullName.Replace('\\', '/'))
                || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000
                || (total += entry.Length) > 500L * 1024 * 1024) throw new InvalidDataException("更新包路径或大小无效");
        }
        foreach (var required in new[] { "BatteryDisplay.exe", "BatteryDisplay.dll", "BatteryDisplay.deps.json", "BatteryDisplay.runtimeconfig.json", "resources.pri", "App.xbf", "periring.ico" })
            if (!names.Contains(required)) throw new InvalidDataException("更新包缺少文件：" + required);
        Directory.CreateDirectory(stage);
        foreach (var entry in archive.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            string path = Path.Combine(stage, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
        }
        return names.ToArray();
    }
    internal static async Task VerifyHashAsync(string path, string expected, CancellationToken token)
    {
        using var file = File.OpenRead(path);
        string actual = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("更新包 SHA256 校验失败");
    }
    public static async Task<UpdatePlan> PrepareAsync(UpdateResult release, IProgress<string> progress, CancellationToken token,
        HttpClient? transport = null, Version? current = null, string? installDirectory = null)
    {
        if (!release.Available || release.Download is null || release.Sha256 is not { Length: 64 }
            || release.Size is <= 0 or > MaximumDownload || !UpdateService.TryVersion(release.LatestVersion, out var version)
            || version <= (current ?? UpdateService.CurrentVersion)) throw new InvalidDataException("此版本缺少可验证的自动更新附件");
        var expected = new Uri($"{UpdateService.Repository}/releases/download/v{release.LatestVersion}/PeriRing-v{release.LatestVersion}-win-x64.zip");
        if (release.Download != expected) throw new InvalidDataException("更新地址与版本不匹配");
        string targetDir = (installDirectory ?? AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        string workspace = Path.Combine(Path.GetTempPath(), "PeriRing-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        try
        {
        using var lease = new FileStream(Path.Combine(workspace, "active.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        string zip = Path.Combine(workspace, "update.zip");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        using var ownedClient = transport is null ? new HttpClient { Timeout = Timeout.InfiniteTimeSpan } : null;
        var http = transport ?? ownedClient!;
        bool downloaded = false;
        if (await TrySelectAppPatchAsync(http, release, targetDir, progress, timeout.Token))
        {
            try
            {
                await DownloadVerifiedAsync(http, release.AppDownload!, zip, release.AppSize, release.AppSha256!,
                    "正在下载增量更新…", progress, timeout.Token);
                downloaded = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException)
            {
                if (File.Exists(zip)) File.Delete(zip);
            }
        }
        if (!downloaded)
            await DownloadVerifiedAsync(http, release.Download, zip, release.Size, release.Sha256,
                "正在下载更新…", progress, timeout.Token);
        string stage = Path.Combine(workspace, "stage");
        var files = Extract(zip, stage);
        string productVersion = FileVersionInfo.GetVersionInfo(Path.Combine(stage, "BatteryDisplay.dll")).ProductVersion?.Split('+')[0] ?? "";
        if (!UpdateService.TryVersion(productVersion, out var actual) || actual != version) throw new InvalidDataException("更新包内版本不匹配");
        return new(Environment.ProcessId, targetDir, stage,
            Path.Combine(workspace, "backup"), Path.Combine(workspace, "healthy"), files);
        }
        catch
        {
            try
            {
                if (IsOwnedUpdateWorkspace(workspace)) Directory.Delete(workspace, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }
    public static void Launch(UpdatePlan plan)
    {
        string workspace = Path.GetDirectoryName(plan.Stage)!;
        using var resource = typeof(AutoUpdate).Assembly.GetManifestResourceStream("BatteryDisplay.tools.Apply-Update.ps1")!;
        using (var file = File.Create(Path.Combine(workspace, "apply.ps1"))) resource.CopyTo(file);
        string planPath = Path.Combine(workspace, "plan.json");
        File.WriteAllText(planPath, JsonSerializer.Serialize(plan));
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
        { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(workspace, "apply.ps1"), "-PlanPath", planPath }) start.ArgumentList.Add(arg);
        Process.Start(start)?.Dispose();
    }
}
