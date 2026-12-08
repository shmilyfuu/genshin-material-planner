using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GenshinPlanner;

internal sealed class UpdateHost
{
    private const string Repository = "shmilyfuu/genshin-material-planner";
    private const string MirrorProject = "genshin-material-planner";
    private const string MirrorBase = "https://cnb.cool/ethanshmily/github-mirror/-/releases/download/";
    private const string ExeName = "GenshinPlanner.exe";
    private const string StagePrefix = ".planner-update-";
    private const long MaxPackageSize = 512L * 1024 * 1024;
    private const long MaxExtractSize = 1024L * 1024 * 1024;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly Regex TagPattern = new(@"^desktop-v((?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)(?:\.[1-9]\d*)?)$", RegexOptions.CultureInvariant);
    private static readonly Regex StagePattern = new(@"^\.planner-update-[0-9a-f]{32}$", RegexOptions.CultureInvariant);
    private Release? _candidate;
    private bool _preparing;
    private DownloadAttempt? _downloadAttempt;

    private sealed class DownloadAttempt(Release release, CancellationTokenSource cancellation)
    {
        internal Release Release { get; } = release;
        internal CancellationTokenSource Cancellation { get; } = cancellation;
        internal Release? Alternate { get; set; }
        internal bool Checking { get; set; }
    }
    private sealed class SourceSwitchException(Release alternate) : OperationCanceledException("用户切换下载线路。")
    {
        internal Release Alternate { get; } = alternate;
    }

    internal sealed class DownloadSpeedMonitor
    {
        internal const double WindowSeconds = 20;
        internal const double MinimumBytesPerSecond = 1_250_000;
        internal const double MinimumRemainingSeconds = 20;
        private long _previousBytes;
        private double _previousTime;
        private bool _reported;

        internal bool Observe(long bytes, double seconds, long total)
        {
            if (_reported || seconds - _previousTime < WindowSeconds) return false;
            var speed = Math.Max(0, bytes - _previousBytes) / (seconds - _previousTime);
            _previousBytes = bytes;
            _previousTime = seconds;
            if (total <= bytes || speed >= MinimumBytesPerSecond ||
                (speed > 0 && (total - bytes) / speed <= MinimumRemainingSeconds)) return false;
            _reported = true;
            return true;
        }
    }

    internal sealed record Release(Version Version, string ZipUrl, string HashUrl, long Size, string Notes, bool CNB,
        string? Digest = null, string? HashDigest = null);
    internal sealed record Progress(string phase, long completed = 0, long total = 0, double bytesPerSecond = 0,
        string source = "", bool slow = false, bool canSwitch = false);

    static UpdateHost()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("GenshinPlanner/desktop-updater");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    internal static Version CurrentVersion
    {
        get
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);
            return NormalizeVersion(version);
        }
    }

    internal static Version NormalizeVersion(Version version) => version.Revision > 0
        ? new Version(version.Major, version.Minor, Math.Max(0, version.Build), version.Revision)
        : new Version(version.Major, version.Minor, Math.Max(0, version.Build));

    private static string Api => "https://api.github.com/repos/" + Repository;

    public async Task<object> CheckAsync(bool preferCnb = false, bool acceptTests = false)
    {
        _candidate = null;
        _candidate = await CheckSourcesAsync(Http, CurrentVersion, preferCnb, acceptTests);
        return new
        {
            current = CurrentVersion.ToString(),
            available = _candidate is not null,
            latest = _candidate?.Version.ToString(),
            notes = _candidate?.Notes,
            source = _candidate is null ? null : SourceName(_candidate),
            prerelease = _candidate?.Version.Revision > 0
        };
    }

    internal static async Task<Release?> CheckSourcesAsync(HttpClient client, Version current, bool preferCnb = false, bool acceptTests = false)
    {
        try { return await FindReleaseAsync(client, preferCnb, current, acceptTests: acceptTests); }
        catch (Exception primary) when (IsRemoteFailure(primary))
        {
            try { return await FindReleaseAsync(client, !preferCnb, current, acceptTests: acceptTests); }
            catch (Exception fallback) when (IsRemoteFailure(fallback))
            {
                throw new InvalidOperationException($"{(preferCnb ? "CNB" : "GitHub")}：{primary.Message}；{(preferCnb ? "GitHub" : "CNB")}：{fallback.Message}", fallback);
            }
        }
    }

    private static bool IsRemoteFailure(Exception error) => error is HttpRequestException
        or HttpIOException or OperationCanceledException or InvalidDataException
        or System.Text.Json.JsonException or InvalidOperationException or FormatException;

    private static async Task<JsonNode> GetJsonAsync(HttpClient client, string url, CancellationToken token)
    {
        using var response = await client.GetAsync(url, token);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(token))
            ?? throw new InvalidDataException("更新信息格式无效。");
    }

    private static Version? ReleaseVersion(JsonObject release, bool cnb, bool acceptTests)
    {
        var tag = release["tag_name"]?.GetValue<string>() ?? "";
        if (cnb)
        {
            var prefix = MirrorProject + "-v";
            if (!tag.StartsWith(prefix, StringComparison.Ordinal)) return null;
            tag = "desktop-v" + tag[prefix.Length..];
        }
        var match = TagPattern.Match(tag);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version) ||
            release["draft"]?.GetValue<bool>() != false) return null;
        bool isTest = version.Revision > 0;
        if (release["prerelease"]?.GetValue<bool>() != isTest || (isTest && !acceptTests)) return null;
        return version;
    }

    internal static async Task<Release?> FindReleaseAsync(HttpClient client, bool cnb, Version current, Version? target = null, bool acceptTests = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = timeout.Token;
        if (cnb)
        {
            var manifest = await GetJsonAsync(client, MirrorBase + "manifests/" + MirrorProject + ".json", token) as JsonObject
                ?? throw new InvalidDataException("CNB 版本清单格式无效。");
            if (manifest["schema"]?.GetValue<int>() != 1 || manifest["project"]?.GetValue<string>() != MirrorProject
                || manifest["releases"] is not JsonArray entries)
                throw new InvalidDataException("CNB 版本清单格式无效。");
            var match = entries.OfType<JsonObject>().Where(r => ReleaseVersion(r, true, acceptTests) is Version v
                && v > current && (target is null || v == target)).OrderByDescending(r => ReleaseVersion(r, true, acceptTests)).FirstOrDefault();
            if (match is null && target is not null) throw new InvalidDataException("备用线路未提供目标版本。");
            return match is null ? null : ParseRelease(match, current, true, acceptTests);
        }
        var api = Api;
        JsonObject? selected;
        if (target is not null)
        {
            selected = await GetJsonAsync(client, $"{api}/releases/tags/desktop-v{target}", token) as JsonObject
                ?? throw new InvalidDataException("更新信息格式无效。");
            if (ReleaseVersion(selected, cnb, acceptTests) != target)
                throw new InvalidDataException("备用线路未提供目标版本。");
        }
        else
        {
            var candidates = new List<JsonObject>();
            for (int page = 1; ; page++)
            {
                var releases = await GetJsonAsync(client, $"{api}/releases?per_page=100&page={page}", token) as JsonArray
                    ?? throw new InvalidDataException("更新信息格式无效。");
                candidates.AddRange(releases.OfType<JsonObject>());
                if (releases.Count < 100) break;
            }
            selected = candidates.Where(r => ReleaseVersion(r, cnb, acceptTests) is Version v && v > current)
                .OrderByDescending(r => ReleaseVersion(r, cnb, acceptTests)).FirstOrDefault();
            if (selected is null) return null;
        }
        return ParseRelease(selected, current, false, acceptTests);
    }

    private static Release ParseRelease(JsonObject release, Version current, bool cnb, bool acceptTests)
    {
        var version = ReleaseVersion(release, cnb, acceptTests);
        if (version is null || version <= current)
            throw new InvalidDataException("更新版本无效。");
        var tag = $"desktop-v{version}";
        var filename = $"GenshinPlanner-WebView2-v{version}{(version.Revision > 0 ? "-test" : "")}-win-x64.zip";
        var assets = release["assets"] as JsonArray ?? throw new InvalidDataException("更新文件列表缺失。");
        JsonNode FindAsset(string name) =>
            assets.SingleOrDefault(a => a?["name"]?.GetValue<string>() == name)
            ?? throw new InvalidDataException("更新文件缺失：" + name);
        string AssetUrl(JsonNode asset, string name)
        {
            if (cnb)
            {
                var expectedTag = MirrorProject + (version.Revision > 0 ? "-test" : "");
                var downloadTag = release["download_tag"]?.GetValue<string>() ?? MirrorProject;
                if (downloadTag != expectedTag && downloadTag != MirrorProject)
                    throw new InvalidDataException("CNB 下载分类无效。");
                return $"{MirrorBase}{downloadTag}/{name}";
            }
            var raw = asset["browser_download_url"]?.GetValue<string>() ?? "";
            var expected = $"https://github.com/{Repository}/releases/download/{tag}/{name}";
            if (raw == expected) return raw;
            throw new InvalidDataException("更新文件地址无效。");
        }
        string? AssetDigest(JsonNode asset)
        {
            var raw = asset["digest"]?.GetValue<string>() ?? "";
            if (Regex.IsMatch(raw, @"^sha256:[0-9a-fA-F]{64}$")) return raw[7..];
            if (cnb) throw new InvalidDataException("CNB 版本清单缺少有效 SHA-256。");
            return null;
        }
        var zip = FindAsset(filename);
        var checksum = FindAsset(filename + ".sha256");
        long size = zip["size"]?.GetValue<long>() ?? 0;
        if (size <= 0 || size > MaxPackageSize)
            throw new InvalidDataException("更新包大小超出范围。");
        if (cnb && (checksum["size"]?.GetValue<long>() is not long hashSize || hashSize <= 0 || hashSize > 1024))
            throw new InvalidDataException("CNB 校验文件大小无效。");
        var notes = release["body"]?.GetValue<string>() ?? "";
        return new Release(version, AssetUrl(zip, filename), AssetUrl(checksum, filename + ".sha256"),
            size, notes[..Math.Min(notes.Length, 12000)], cnb, AssetDigest(zip), AssetDigest(checksum));
    }

    private static async Task DownloadAsync(string url, string path, long limit, CancellationToken token, Action<Progress>? progress = null,
        string sourceName = "", bool allowSwitch = false)
    {
        using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        connectTimeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, connectTimeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("更新下载必须使用 HTTPS。");
        if (response.Content.Headers.ContentLength is long size && size > limit)
            throw new InvalidDataException("更新文件大小超出范围。");
        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        byte[] buffer = new byte[65536];
        long total = 0, previous = 0;
        var watch = Stopwatch.StartNew();
        double previousTime = 0;
        long expectedLength = response.Content.Headers.ContentLength ?? (limit < MaxPackageSize ? limit : 0);
        var speedMonitor = new DownloadSpeedMonitor();
        progress?.Invoke(new Progress("download", 0, expectedLength, source: sourceName, canSwitch: allowSwitch));
        while (true)
        {
            using var idleTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            idleTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            int count = await source.ReadAsync(buffer, idleTimeout.Token);
            if (count == 0) break;
            total += count;
            if (total > limit) throw new InvalidDataException("更新文件大小超出范围。");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            double now = watch.Elapsed.TotalSeconds;
            if (now - previousTime >= .2 || total == expectedLength)
            {
                bool slow = allowSwitch && speedMonitor.Observe(total, now, expectedLength);
                progress?.Invoke(new Progress("download", total, expectedLength, (total - previous) / Math.Max(.001, now - previousTime),
                    sourceName, slow, allowSwitch));
                previous = total; previousTime = now;
            }
        }
        if (expectedLength > 0 && response.Content.Headers.ContentLength is not null && total != expectedLength)
            throw new InvalidDataException("更新文件下载不完整。");
        progress?.Invoke(new Progress("download", total, total, source: sourceName));
    }

    private static string SourceName(Release release) => release.CNB ? "CNB" : "GitHub";

    private static Release MatchFallback(Release original, Release alternate)
    {
        if (original.Version != alternate.Version || original.CNB == alternate.CNB)
            throw new InvalidDataException("备用线路未提供相同版本。");
        if (original.Digest is not null && alternate.Digest is not null
            && !original.Digest.Equals(alternate.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("两条更新线路的版本校验值不一致。");
        if (original.Size > 0 && alternate.Size > 0 && original.Size != alternate.Size)
            throw new InvalidDataException("两条更新线路的文件大小不一致。");
        return alternate with { Digest = original.Digest ?? alternate.Digest };
    }

    public async Task<bool> SwitchSourceAsync()
    {
        var attempt = _downloadAttempt;
        if (attempt is null || attempt.Checking || attempt.Cancellation.IsCancellationRequested) return false;
        attempt.Checking = true;
        try
        {
            var alternate = await FindReleaseAsync(Http, !attempt.Release.CNB, CurrentVersion, attempt.Release.Version, acceptTests: attempt.Release.Version.Revision > 0)
                ?? throw new InvalidDataException("备用线路未提供目标版本。");
            alternate = MatchFallback(attempt.Release, alternate);
            if (_downloadAttempt != attempt || attempt.Cancellation.IsCancellationRequested) return false;
            attempt.Alternate = alternate;
            attempt.Cancellation.Cancel();
            return true;
        }
        catch (Exception error) when (IsRemoteFailure(error))
        {
            if (_downloadAttempt != attempt || attempt.Cancellation.IsCancellationRequested) return false;
            throw new InvalidOperationException("备用线路暂不可用，当前下载继续进行：" + error.Message, error);
        }
        finally { attempt.Checking = false; }
    }

    public async Task<bool> PrepareAsync(string requestedVersion, Action<Progress>? progress = null)
    {
        if (_preparing) throw new InvalidOperationException("更新正在准备。");
        var release = _candidate;
        if (release is null || release.Version.ToString() != requestedVersion || release.Version <= CurrentVersion)
            throw new InvalidOperationException("请重新检查更新。");
        var root = Path.GetFullPath(AppContext.BaseDirectory);
        var exe = Path.Combine(root, ExeName);
        if (!SamePath(Environment.ProcessPath ?? "", exe))
            throw new InvalidOperationException("请从正式便携版程序启动更新。");
        _preparing = true;
        var stage = Path.Combine(root, StagePrefix + Guid.NewGuid().ToString("N"));
        bool handedOff = false;
        try
        {
            Directory.CreateDirectory(stage);
            var package = Path.Combine(stage, "package.zip");
            var checksum = Path.Combine(stage, "package.sha256");
            try { await DownloadVerifiedAsync(release, package, checksum, progress, allowSwitch: true); }
            catch (Exception primary) when (IsRemoteFailure(primary))
            {
                File.Delete(package);
                File.Delete(checksum);
                var manual = primary as SourceSwitchException;
                progress?.Invoke(new Progress(manual is null
                    ? (release.CNB ? "fallback-github" : "fallback-cnb")
                    : (release.CNB ? "switch-github" : "switch-cnb")));
                try
                {
                    var fallback = manual?.Alternate ?? MatchFallback(release,
                        await FindReleaseAsync(Http, !release.CNB, CurrentVersion, release.Version, acceptTests: release.Version.Revision > 0)
                        ?? throw new InvalidDataException("备用线路未提供目标版本。"));
                    await DownloadVerifiedAsync(fallback, package, checksum, progress);
                }
                catch (Exception secondary) when (IsRemoteFailure(secondary))
                {
                    throw new InvalidOperationException(
                        $"{(release.CNB ? "CNB" : "GitHub")}：{primary.Message}；{(release.CNB ? "GitHub" : "CNB")}：{secondary.Message}", secondary);
                }
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var payload = Path.Combine(stage, "payload");
            await Task.Run(() => ExtractPackage(package, payload, progress), timeout.Token);
            var published = FileVersionInfo.GetVersionInfo(Path.Combine(payload, ExeName));
            if (published.FileMajorPart != release.Version.Major || published.FileMinorPart != release.Version.Minor
                || published.FileBuildPart != release.Version.Build
                || published.FilePrivatePart != Math.Max(0, release.Version.Revision))
                throw new InvalidDataException("更新包程序版本与发布版本不符。");
            File.Delete(package);
            File.Delete(checksum);
            var helper = Path.Combine(stage, "helper.exe");
            File.Copy(exe, helper, false);
            var info = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = stage };
            info.ArgumentList.Add("--apply-update");
            info.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            progress?.Invoke(new Progress("handoff"));
            using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动更新进程。");
            var ready = Path.Combine(stage, "helper-ready");
            try
            {
                var watch = Stopwatch.StartNew();
                while (!File.Exists(ready))
                {
                    if (process.HasExited || watch.Elapsed > TimeSpan.FromSeconds(30))
                        throw new InvalidOperationException("更新进程未完成准备。");
                    await Task.Delay(100, timeout.Token);
                }
            }
            catch
            {
                if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); }
                throw;
            }
            handedOff = true;
            return true;
        }
        finally
        {
            _preparing = false;
            if (!handedOff) TryDelete(stage);
        }
    }

    private async Task DownloadVerifiedAsync(Release release, string package, string checksum, Action<Progress>? progress,
        bool allowSwitch = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        progress?.Invoke(new Progress("connect", source: SourceName(release)));
        await DownloadAsync(release.HashUrl, checksum, 1024, timeout.Token);
        var checksumBytes = await File.ReadAllBytesAsync(checksum, timeout.Token);
        if (release.HashDigest is not null && !Convert.ToHexString(SHA256.HashData(checksumBytes)).Equals(release.HashDigest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("校验文件与发布清单不符。");
        var expected = (await File.ReadAllTextAsync(checksum, timeout.Token)).Trim();
        if (!Regex.IsMatch(expected, @"^[0-9a-fA-F]{64}$"))
            throw new InvalidDataException("SHA256 校验文件格式无效。");
        if (release.Digest is not null && !expected.Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新包校验值与发布清单不符。");
        using var downloadCancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var attempt = allowSwitch ? new DownloadAttempt(release, downloadCancellation) : null;
        _downloadAttempt = attempt;
        try
        {
            await DownloadAsync(release.ZipUrl, package, release.Size > 0 ? release.Size : MaxPackageSize,
                downloadCancellation.Token, progress, SourceName(release), allowSwitch);
        }
        catch (OperationCanceledException) when (attempt?.Alternate is not null)
        {
            throw new SourceSwitchException(attempt.Alternate);
        }
        finally
        {
            if (_downloadAttempt == attempt) _downloadAttempt = null;
        }
        var actualSize = new FileInfo(package).Length;
        if (actualSize <= 0 || (release.Size > 0 && actualSize != release.Size))
            throw new InvalidDataException("更新包下载不完整。");
        await using var stream = File.OpenRead(package);
        var actual = Convert.ToHexString(await HashWithProgressAsync(stream, timeout.Token, progress));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新包 SHA256 校验失败。");
    }

    internal static async Task<byte[]> HashWithProgressAsync(Stream stream, CancellationToken token, Action<Progress>? progress = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536]; long completed = 0;
        var total = stream.Length; var watch = Stopwatch.StartNew();
        progress?.Invoke(new Progress("verify", 0, total));
        int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), token)) > 0)
        {
            hash.AppendData(buffer, 0, count); completed += count;
            if (watch.ElapsedMilliseconds >= 150 || completed == total)
            { progress?.Invoke(new Progress("verify", completed, total)); watch.Restart(); }
        }
        return hash.GetHashAndReset();
    }

    internal static void ExtractPackage(string package, string destination, Action<Progress>? progress = null)
    {
        Directory.CreateDirectory(destination);
        using var archive = ZipFile.OpenRead(package);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long size = 0, extracted = 0;
        long total = archive.Entries.Sum(entry => entry.Length);
        if (total > MaxExtractSize || archive.Entries.Count > 20000)
            throw new InvalidDataException("更新包解压大小超出范围。");
        progress?.Invoke(new Progress("extract", 0, total));
        var buffer = new byte[65536]; var watch = Stopwatch.StartNew();
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name == "data/" && entry.Length == 0) continue;
            bool directory = name.EndsWith('/');
            var parts = name.TrimEnd('/').Split('/');
            if (parts.Any(s => s.Length == 0 || s is "." or ".." || s.EndsWith('.') || s.EndsWith(' ')
                || s.Any(c => char.IsControl(c) || ":*?\"<>|".Contains(c))))
                throw new InvalidDataException("更新包包含无效路径。");
            bool allowed = (!directory && name == ExeName)
                || (directory && (name == "resources/" || name == "resources/wwwroot/"))
                || name.StartsWith("resources/wwwroot/", StringComparison.Ordinal);
            if (!allowed || !seen.Add(string.Join("/", parts)) || ((uint)entry.ExternalAttributes & 0xF0000000u) == 0xA0000000u)
                throw new InvalidDataException("更新包包含不允许的文件。");
            size += entry.Length;
            if (size > MaxExtractSize || seen.Count > 20000)
                throw new InvalidDataException("更新包解压大小超出范围。");
            var target = Path.GetFullPath(Path.Combine(destination, Path.Combine(parts)));
            if (!target.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新文件路径超出范围。");
            if (directory) Directory.CreateDirectory(target);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var input = entry.Open();
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    extracted += count;
                    if (extracted > total || extracted > MaxExtractSize) throw new InvalidDataException("更新包解压大小超出范围。");
                    output.Write(buffer, 0, count);
                    if (watch.ElapsedMilliseconds >= 150 || extracted == total)
                    { progress?.Invoke(new Progress("extract", extracted, total)); watch.Restart(); }
                }
            }
        }
        if (!File.Exists(Path.Combine(destination, ExeName))
            || !File.Exists(Path.Combine(destination, "resources", "wwwroot", "index.html"))
            || !File.Exists(Path.Combine(destination, "resources", "wwwroot", "desktop-app.mjs")))
            throw new InvalidDataException("更新包缺少程序或界面资源。");
        if (extracted != total) throw new InvalidDataException("更新包解压长度不符。");
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    internal static string ValidateStage(string root, string name)
    {
        if (!StagePattern.IsMatch(name)) throw new InvalidDataException("更新目录无效。");
        var stage = Path.Combine(root, name);
        if (!Directory.Exists(stage) || (File.GetAttributes(stage) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("更新目录不存在或无效。");
        return stage;
    }

    internal static void SignalReady(string root, string name)
    {
        var stage = ValidateStage(root, name);
        File.WriteAllText(Path.Combine(stage, "ready"), "ready");
    }

    private static void MoveWithRetry(Action action)
    {
        for (int i = 0; ; i++)
        {
            try { action(); return; }
            catch (IOException) when (i < 30) { Thread.Sleep(200); }
            catch (UnauthorizedAccessException) when (i < 30) { Thread.Sleep(200); }
        }
    }

    internal static void InstallFiles(string root, string stage, Action launchAndCheck)
    {
        var payload = Path.Combine(stage, "payload");
        var backup = Path.Combine(stage, "backup");
        Directory.CreateDirectory(backup);
        var exe = Path.Combine(root, ExeName);
        var resources = Path.Combine(root, "resources");
        var oldExe = Path.Combine(backup, ExeName);
        var oldResources = Path.Combine(backup, "resources");
        bool savedExe = false, savedResources = false, newExe = false, newResources = false;
        try
        {
            MoveWithRetry(() => File.Move(exe, oldExe)); savedExe = true;
            MoveWithRetry(() => Directory.Move(resources, oldResources)); savedResources = true;
            MoveWithRetry(() => File.Move(Path.Combine(payload, ExeName), exe)); newExe = true;
            MoveWithRetry(() => Directory.Move(Path.Combine(payload, "resources"), resources)); newResources = true;
            launchAndCheck();
        }
        catch (Exception installError)
        {
            var restoreErrors = new List<Exception>();
            void Restore(Action action) { try { MoveWithRetry(action); } catch (Exception e) { restoreErrors.Add(e); } }
            if (newResources) Restore(() => Directory.Move(resources, Path.Combine(payload, "resources")));
            if (newExe) Restore(() => File.Move(exe, Path.Combine(payload, ExeName)));
            if (savedResources) Restore(() => Directory.Move(oldResources, resources));
            if (savedExe) Restore(() => File.Move(oldExe, exe));
            if (restoreErrors.Count > 0)
                throw new InvalidOperationException("更新失败，自动恢复未完成。原程序备份位于：" + backup,
                    new AggregateException(new[] { installError }.Concat(restoreErrors)));
            throw new InvalidOperationException("更新失败，原程序已恢复：" + installError.Message, installError);
        }
        TryDelete(backup);
        File.WriteAllText(Path.Combine(stage, "complete"), "complete");
    }

    internal static void ApplyFromHelper(int parentId, Action<string>? progress = null)
    {
        var stage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        var root = Path.GetDirectoryName(stage) ?? throw new InvalidDataException("更新目录无效。");
        ValidateStage(root, Path.GetFileName(stage));
        if (!SamePath(Environment.ProcessPath ?? "", Path.Combine(stage, "helper.exe")))
            throw new InvalidOperationException("更新进程路径无效。");
        using var gate = InstanceCoordinator.OpenUpdateGate(root);
        if (!InstanceCoordinator.Wait(gate, 30000)) throw new InvalidOperationException("其他更新正在运行。");
        try
        {
        var exe = Path.Combine(root, ExeName);
        File.WriteAllText(Path.Combine(stage, "helper-ready"), "ready");
        progress?.Invoke("正在等待主程序退出…");
        Process? parent = null;
        try { parent = Process.GetProcessById(parentId); } catch (ArgumentException) { }
        using (parent)
        {
            if (parent is not null && !parent.HasExited)
            {
                if (!SamePath(parent.MainModule?.FileName ?? "", exe))
                    throw new InvalidOperationException("主程序进程与更新目录不匹配。");
                if (!parent.WaitForExit(60000)) throw new InvalidOperationException("等待主程序退出超时。");
            }
        }
        try
        {
            progress?.Invoke("正在安装更新文件…");
            InstallFiles(root, stage, () =>
            {
                progress?.Invoke("正在启动并验证新版本…");
                var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = root };
                info.ArgumentList.Add("--update-ready");
                info.ArgumentList.Add(Path.GetFileName(stage));
                using var app = Process.Start(info) ?? throw new InvalidOperationException("新版程序无法启动。");
                var ready = Path.Combine(stage, "ready");
                var watch = Stopwatch.StartNew();
                try
                {
                    while (watch.Elapsed < TimeSpan.FromSeconds(60))
                    {
                        if (app.HasExited) throw new InvalidOperationException("新版程序启动后退出。");
                        if (File.Exists(ready)) return;
                        Thread.Sleep(250);
                    }
                    throw new InvalidOperationException("新版程序未完成启动。");
                }
                catch
                {
                    if (!app.HasExited) { app.Kill(entireProcessTree: true); app.WaitForExit(10000); }
                    throw;
                }
            });
        }
        catch
        {
            progress?.Invoke("正在恢复原程序…");
            // Relaunch the restored version only when the backup was fully restored.
            if (File.Exists(exe) && Directory.Exists(Path.Combine(root, "resources"))
                && !File.Exists(Path.Combine(stage, "backup", ExeName))
                && !Directory.Exists(Path.Combine(stage, "backup", "resources")))
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = root });
            throw;
        }
        }
        finally { gate.ReleaseMutex(); }
    }

    internal static void CleanupCompleted(string root)
    {
        foreach (var dir in Directory.EnumerateDirectories(root, StagePrefix + "*"))
        {
            if (!StagePattern.IsMatch(Path.GetFileName(dir)) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
            if (File.Exists(Path.Combine(dir, "complete"))) TryDelete(dir);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
