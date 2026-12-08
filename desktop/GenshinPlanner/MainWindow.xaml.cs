using Microsoft.Web.WebView2.Core;
using System.ComponentModel;
using System.Globalization;
using Microsoft.Win32;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;

namespace GenshinPlanner;

public partial class MainWindow : Window
{
    private static readonly HttpClient Http = new()
    {
        BaseAddress = new Uri("https://static.nanoka.cc/"),
        Timeout = TimeSpan.FromSeconds(8)
    };

    private readonly string _dataDir = Path.Combine(AppContext.BaseDirectory, "data");
    private readonly UpdateHost _updates = new();
    private readonly MiyousheHost _mys = new(Path.Combine(AppContext.BaseDirectory, "data"));
    private string StateFile => Path.Combine(_dataDir, "planner.json");
    private string LayoutFile => Path.Combine(_dataDir, "desktop-layout.json");
    private readonly object _layoutLock = new();
    private readonly SemaphoreSlim _stateGate = new(1, 1);
    private bool _stateLoaded, _uiReady, _closePending, _allowClose;
    private string CacheDir => Path.Combine(_dataDir, "NanokaCache");
    private readonly ResourceCache _resourceCache = new();

    public MainWindow()
    {
        InitializeComponent();
        RestoreWindowLayout();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_dataDir);
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(_dataDir, "WebView2"));
            await Browser.EnsureCoreWebView2Async(environment);
            Browser.ZoomFactor = 1.00;
            var core = Browser.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsWebMessageEnabled = true;
            core.SetVirtualHostNameToFolderMapping(
                "planner.local",
                Path.Combine(AppContext.BaseDirectory, "resources", "wwwroot"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.AddWebResourceRequestedFilter("https://planner-assets.local/assets/gi/*", CoreWebView2WebResourceContext.Image);
            core.WebResourceRequested += OnIconRequested;
            core.WebMessageReceived += OnWebMessageReceived;
            Browser.Source = new Uri("https://planner.local/index.html");
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "WebView2 启动失败",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private readonly SemaphoreSlim _imageDownloads = new(8);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _imageLocks = new();
    private static string? ImageMime(byte[] b)
    {
        if (b.Length >= 24 && b.AsSpan(0,8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10})) return "image/png";
        if (b.Length >= 16 && Encoding.ASCII.GetString(b,0,4) == "RIFF" && Encoding.ASCII.GetString(b,8,4) == "WEBP") return "image/webp";
        if (b.Length >= 4 && b[0] == 255 && b[1] == 216 && b[^2] == 255 && b[^1] == 217) return "image/jpeg";
        return null;
    }
    private static readonly HttpClient IconHttp = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _imageHostCooldown = new();
    private static IEnumerable<Uri> IconCandidates(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var material = name.StartsWith("UI_ItemIcon_", StringComparison.Ordinal);
        string? folder = name.StartsWith("UI_AvatarIcon_", StringComparison.Ordinal) ? "AvatarIcon" :
            name.StartsWith("UI_EquipIcon_", StringComparison.Ordinal) ? "EquipIcon" : material ? "ItemIcon" : null;
        if (folder is not null)
            yield return new Uri($"https://static-tiny.snapgenshin.cn/{folder}/{name}.png");
        if (material)
            yield return new Uri("https://api.lunaris.moe/data/assets/items/" + name + ".webp");
        yield return new Uri("https://static.nanoka.cc/assets/gi/" + name + ".webp");
        var amber = new Uri("https://gi.yatta.moe/assets/UI/" + name + ".png");
        var enka = new Uri("https://enka.network/ui/" + name + ".png");
        yield return material ? amber : enka;
        yield return material ? enka : amber;
        yield return new Uri("https://static.nanoka.cc/gi/UI/" + name + ".webp");
        yield return new Uri("https://static.nanoka.cc/assets/gi/" + name + ".png");
    }
    private void ReportAssetSource(string source, string phase)
    {
        try { Reply(new { @event = "asset.source", source, phase }); }
        catch (Exception) { }
    }
    private static string AssetSourceName(Uri candidate) => candidate.Host switch
    {
        "static-tiny.snapgenshin.cn" => "Snap Hutao",
        "static.nanoka.cc" => "Nanoka",
        "api.lunaris.moe" => "Lunaris",
        "enka.network" => "Enka",
        "gi.yatta.moe" => "Yatta",
        _ => candidate.Host
    };
    private async Task<byte[]> ReadIconAsync(string path, bool cacheOnly)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var key = name;
        var dir = Path.Combine(CacheDir, "images");
        var file = Path.Combine(dir, name + ".img");
        var missingFile = Path.Combine(dir, name + ".missing");
        var legacyKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("/assets/gi/" + name + ".webp"))).ToLowerInvariant();
        var legacyFile = Path.Combine(dir, legacyKey + ".img");
        var gate = _imageLocks.GetOrAdd(key, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            if (File.Exists(file))
            {
                var cached = await File.ReadAllBytesAsync(file);
                if (ImageMime(cached) is not null) return cached;
                File.Delete(file);
            }
            if (File.Exists(legacyFile))
            {
                var cached = await File.ReadAllBytesAsync(legacyFile);
                if (ImageMime(cached) is not null)
                {
                    File.Move(legacyFile, file, true);
                    return cached;
                }
            }
            if (cacheOnly) throw new FileNotFoundException("图标尚未缓存");
            if (File.Exists(missingFile) && File.GetLastWriteTimeUtc(missingFile) > DateTime.UtcNow.AddHours(-24)
                && await File.ReadAllTextAsync(missingFile) == UpdateHost.CurrentVersion.ToString())
                throw new FileNotFoundException("图标暂未收录");
            await _imageDownloads.WaitAsync();
            try
            {
                var allMissing = true;
                foreach (var candidate in IconCandidates(path).Distinct())
                {
                    if (_imageHostCooldown.TryGetValue(candidate.Host, out var until) && until > DateTimeOffset.UtcNow) { allMissing = false; continue; }
                    var source = AssetSourceName(candidate);
                    var succeeded = false;
                    ReportAssetSource(source, "start");
                    try
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        using var request = new HttpRequestMessage(HttpMethod.Get, candidate);
                        request.Headers.TryAddWithoutValidation("Accept", "image/webp,image/png,image/jpeg,image/*;q=0.8");
                        using var response = await IconHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                        if (!response.IsSuccessStatusCode)
                        {
                            if (response.StatusCode != System.Net.HttpStatusCode.NotFound) allMissing = false;
                            if ((int)response.StatusCode >= 500 || (int)response.StatusCode == 429)
                                _imageHostCooldown[candidate.Host] = DateTimeOffset.UtcNow.AddSeconds(30);
                            continue;
                        }
                        var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
                        if (bytes.Length > 8 * 1024 * 1024 || ImageMime(bytes) is null) { allMissing = false; continue; }
                        Directory.CreateDirectory(dir);
                        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                        try { await File.WriteAllBytesAsync(temp, bytes); File.Move(temp, file, true); }
                        finally { if (File.Exists(temp)) File.Delete(temp); }
                        if (File.Exists(missingFile)) File.Delete(missingFile);
                        succeeded = true;
                        return bytes;
                    }
                    catch (HttpRequestException) { allMissing = false; _imageHostCooldown[candidate.Host] = DateTimeOffset.UtcNow.AddSeconds(30); }
                    catch (OperationCanceledException) { allMissing = false; _imageHostCooldown[candidate.Host] = DateTimeOffset.UtcNow.AddSeconds(30); }
                    finally { ReportAssetSource(source, succeeded ? "success" : "failed"); }
                }
                if (allMissing)
                {
                    Directory.CreateDirectory(dir);
                    await File.WriteAllTextAsync(missingFile, UpdateHost.CurrentVersion.ToString());
                    throw new FileNotFoundException("图标暂未收录");
                }
                throw new IOException("图标暂时无法加载");
            }
            finally { _imageDownloads.Release(); }
        }
        finally { gate.Release(); }
    }
    private async void OnIconRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var uri) || uri.Host != "planner-assets.local" ||
            !Regex.IsMatch(uri.AbsolutePath, @"^/assets/gi/[A-Za-z0-9_.-]+\.(?:webp|png|jpg|jpeg)$", RegexOptions.IgnoreCase) || uri.AbsolutePath.Contains("..")) return;
        var deferral = args.GetDeferral();
        try
        {
            var bytes = await ReadIconAsync(uri.AbsolutePath, uri.Query == "?cache=only");
            args.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", "Content-Type: " + ImageMime(bytes) + "\r\nCache-Control: public, max-age=86400");
        }
        catch (FileNotFoundException)
        {
            args.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(), 404, "Not Found", "Cache-Control: no-store");
        }
        catch
        {
            args.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(), 503, "Unavailable", "Cache-Control: no-store");
        }
        finally { deferral.Complete(); }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        string requestId = "";
        try
        {
            if (args.Source != "https://planner.local/index.html")
                throw new InvalidOperationException("消息来源验证失败。");

            var message = JsonNode.Parse(args.WebMessageAsJson) as JsonObject
                ?? throw new InvalidOperationException("消息格式错误。");
            requestId = message["id"]?.GetValue<string>() ?? "";
            string type = message["type"]?.GetValue<string>() ?? "";
            var data = message["params"] as JsonObject;
            object? result = type switch
            {
                "app.version" => UpdateHost.CurrentVersion.ToString(),
                "app.ready" => SignalReady(),
                "app.closeReady" => CompleteClose(data),
                "update.check" => await _updates.CheckAsync(
                    data?["source"]?.GetValue<string>() == "CNB",
                    data?["acceptTests"]?.GetValue<bool>() == true),
                "update.install" => await _updates.PrepareAsync(data?["version"]?.GetValue<string>() ?? "", ReportUpdateProgress),
                "update.switchSource" => await _updates.SwitchSourceAsync(),
                "ui.layout.load" => ReadLayout(),
                "ui.layout.save" => SaveLayout(data),
                "storage.load" => await LoadStateAsync(),
                "storage.save" => await SaveStateAsync(data),
                "data.fetch" => await FetchNanokaAsync(data),
                "data.lunaris" => await FetchLunarisAsync(data),
                "mys.storage.load" => await _mys.LoadAsync(data),
                "mys.storage.save" => await _mys.SaveAsync(data),
                "mys.request" => await _mys.RequestAsync(data),
                "mys.diagnostics.save" => await SaveInventoryDiagnosticsAsync(data),
                "mys.experience-diagnostics.save" => await SaveInventoryDiagnosticsAsync(data, experience: true),
                "release.fetch" => await FetchReleaseSourceAsync(data),
                "storage.export" => ExportState(data),
                "storage.import" => await ImportStateAsync(),
                _ => throw new InvalidOperationException("未知操作。")
            };
            Reply(new { id = requestId, ok = true, data = result });
            if (type == "update.install" && result is true) { _allowClose = true; Dispatcher.BeginInvoke(new Action(Close)); }
        }
        catch (Exception error)
        {
            Reply(new { id = requestId, ok = false, error = error.Message });
        }
    }

    private bool SignalReady()
    {
        _uiReady = true;
        if (App.UpdateReadyStage is string stage) UpdateHost.SignalReady(AppContext.BaseDirectory, stage);
        return true;
    }

    private void ReportUpdateProgress(UpdateHost.Progress progress)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Browser.CoreWebView2 is not null) Reply(new { @event = "update.progress", progress });
        }));
    }

    private void Reply(object response)
    {
        Browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(response));
    }

    private JsonObject ReadLayout()
    {
        lock (_layoutLock)
        {
            try
            {
                if (File.Exists(LayoutFile))
                    return JsonNode.Parse(File.ReadAllText(LayoutFile)) as JsonObject ?? new JsonObject();
            }
            catch (Exception) { /* An invalid layout uses the default window geometry. */ }
            return new JsonObject();
        }
    }

    private void WriteLayout(JsonObject settings)
    {
        lock (_layoutLock)
        {
            Directory.CreateDirectory(_dataDir);
            string temporary = LayoutFile + ".tmp";
            File.WriteAllText(temporary, settings.ToJsonString());
            File.Move(temporary, LayoutFile, true);
        }
    }

    private bool SaveLayout(JsonObject? data)
    {
        const int columnCount = 2;
        if (data?["layout"]?["columns"] is not JsonArray values || values.Count != columnCount)
            throw new InvalidDataException("列宽配置格式错误。");
        var columns = new double[columnCount];
        for (int index = 0; index < columns.Length; index++)
        {
            if (!double.TryParse(values[index]?.ToString(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value) || value < 100 || value > 4000)
                throw new InvalidDataException("列宽超出范围。");
            columns[index] = value;
        }
        var layout = ReadLayout();
        layout["columns"] = new JsonArray(columns.Select(v => JsonValue.Create(v)).ToArray());
        if (data?["layout"]?["summaryOnlyShort"] is JsonValue preference && preference.TryGetValue<bool>(out var onlyShort))
            layout["summaryOnlyShort"] = onlyShort;
        if (data?["layout"]?["updateSource"] is JsonValue sourceValue && sourceValue.TryGetValue<string>(out var updateSource)
            && updateSource is "GitHub" or "CNB")
            layout["updateSource"] = updateSource;
        if (data?["layout"]?["acceptTests"] is JsonValue testValue && testValue.TryGetValue<bool>(out var acceptTests))
            layout["acceptTests"] = acceptTests;
        WriteLayout(layout);
        return true;
    }

    private void RestoreWindowLayout()
    {
        var settings = ReadLayout()["window"] as JsonObject;
        if (settings is null) return;
        try
        {
            double x = settings["left"]!.GetValue<double>();
            double y = settings["top"]!.GetValue<double>();
            double width = settings["width"]!.GetValue<double>();
            double height = settings["height"]!.GetValue<double>();
            if (!double.IsFinite(x) || !double.IsFinite(y) ||
                !double.IsFinite(width) || !double.IsFinite(height) ||
                width < MinWidth || height < MinHeight || width > 6000 || height > 4000) return;
            var virtualBounds = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var savedBounds = new Rect(x, y, width, height);
            // Require a usable portion of the title bar to remain on a connected display.
            if (!virtualBounds.IntersectsWith(savedBounds) ||
                x > virtualBounds.Right - 120 || y > virtualBounds.Bottom - 60 ||
                x + width < virtualBounds.Left + 120 || y + height < virtualBounds.Top + 60) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = x;
            Top = y;
            Width = width;
            Height = height;
            if (settings["maximized"]?.GetValue<bool>() == true) WindowState = WindowState.Maximized;
        }
        catch (Exception) { /* Use the initial 1600 x 900 window. */ }
    }

    private bool CompleteClose(JsonObject? data)
    {
        if (!_closePending) return false;
        _closePending = false;
        var ok = data?["ok"]?.GetValue<bool>() == true;
        if (!ok && MessageBox.Show(this, "保存失败：" + data?["error"]?.ToString() + "\n仍要退出吗？", "退出程序", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
        _allowClose = true;
        Dispatcher.BeginInvoke(new Action(Close));
        return true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_uiReady && !_allowClose && Browser.CoreWebView2 is not null)
        {
            e.Cancel = true;
            if (!_closePending)
            {
                _closePending = true;
                Reply(new { @event = "app.closing" });
            }
            return;
        }
        try
        {
            var bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (bounds.Width >= MinWidth && bounds.Height >= MinHeight)
            {
                var settings = ReadLayout();
                settings["window"] = new JsonObject
                {
                    ["left"] = bounds.Left, ["top"] = bounds.Top,
                    ["width"] = bounds.Width, ["height"] = bounds.Height,
                    ["maximized"] = WindowState == WindowState.Maximized
                };
                WriteLayout(settings);
            }
        }
        catch (Exception) { /* Layout persistence must not prevent the window closing. */ }
        base.OnClosing(e);
    }

    private async Task<JsonNode?> LoadStateAsync()
    {
        await _stateGate.WaitAsync();
        try
        {
            _stateLoaded = false;
            string text;
            try { text = await File.ReadAllTextAsync(StateFile); }
            catch (FileNotFoundException) { _stateLoaded = true; return null; }
            catch (DirectoryNotFoundException) { _stateLoaded = true; return null; }
            var state = JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("规划文件格式错误。");
            if (state.Count == 0 || (!state.ContainsKey("plans") && !state.ContainsKey("config") && !state.ContainsKey("plannerAccounts")))
                throw new InvalidDataException("规划文件缺少必要数据。");
            _stateLoaded = true;
            return state;
        }
        finally { _stateGate.Release(); }
    }

    private async Task<bool> SaveStateAsync(JsonObject? data)
    {
        var json = data?["state"]?.ToJsonString() ?? throw new InvalidOperationException("缺少数据。");
        if (Encoding.UTF8.GetByteCount(json) > 8 * 1024 * 1024)
            throw new InvalidOperationException("规划数据超过存储限制。");
        await _stateGate.WaitAsync();
        try
        {
            if (!_stateLoaded) throw new InvalidOperationException("原规划尚未成功读取，已禁止覆盖。");
            Directory.CreateDirectory(_dataDir);
            var temp = StateFile + ".tmp";
            await File.WriteAllTextAsync(temp, json);
            if (File.Exists(StateFile)) File.Replace(temp, StateFile, StateFile + ".bak");
            else File.Move(temp, StateFile);
            return true;
        }
        finally { _stateGate.Release(); }
    }

    private async Task<JsonNode> FetchNanokaAsync(JsonObject? data)
    {
        var path = data?["path"]?.GetValue<string>() ?? "";
        if (path.Contains("..", StringComparison.Ordinal) ||
            !Regex.IsMatch(path, @"^/(?:manifest\.json|gi/[A-Za-z0-9_./-]+\.json)$"))
            throw new InvalidOperationException("数据资源路径无效。");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path))).ToLowerInvariant();
        var file = Path.Combine(CacheDir, hash + ".json");
        var mode = data?["mode"]?.GetValue<string>() ?? (data?["force"]?.GetValue<bool>() == true ? "check" : "normal");
        var age = TimeSpan.FromMilliseconds(data?["maxAge"]?.GetValue<double>() ?? 86400000);
        bool Valid(string content)
        {
            if (JsonNode.Parse(content) is not JsonObject root || root.Count == 0 || root.ContainsKey("error")) return false;
            var body = root["data"] as JsonObject ?? root;
            if (path == "/manifest.json")
            {
                var gi = body["gi"] as JsonObject;
                return gi is not null && new[] {"live_version", "liveVersion", "live", "latest_version", "latestVersion", "latest"}
                    .Any(key => gi[key] is JsonValue v && v.TryGetValue<string>(out var value) && !string.IsNullOrWhiteSpace(value));
            }
            if (path.EndsWith("/character.json", StringComparison.Ordinal) || path.EndsWith("/weapon.json", StringComparison.Ordinal))
                return body.Any(entry => Regex.IsMatch(entry.Key, @"^\d+$") && entry.Value is JsonObject);
            return body.ContainsKey("materials") || body.ContainsKey("upgrade_materials");
        }
        var result = await _resourceCache.ReadAsync(Http, path.TrimStart('/'), file, mode, age, Valid);
        return new JsonObject { ["data"] = JsonNode.Parse(result.Content), ["source"] = result.Source, ["hash"] = result.Hash, ["error"] = result.Error };
    }

    private static readonly HttpClient LunarisHttp = new() { BaseAddress = new Uri("https://api.lunaris.moe/"), Timeout = TimeSpan.FromSeconds(8) };
    private async Task<JsonNode> FetchLunarisAsync(JsonObject? data)
    {
        var path = data?["path"]?.GetValue<string>() ?? "";
        if (!Regex.IsMatch(path, @"^/data/(?:version\.json|\d+\.\d+(?:\.\d+)?/(?:(?:charlist|weaponlist|materiallist)\.json|chs/char/\d+\.json))$"))
            throw new InvalidOperationException("Lunaris 资料路径无效。");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path))).ToLowerInvariant();
        var file = Path.Combine(_dataDir, "LunarisCache", hash + ".json");
        var mode = data?["mode"]?.GetValue<string>() ?? "normal";
        bool Valid(string content)
        {
            if (JsonNode.Parse(content) is not JsonObject root || root.Count == 0 || root.ContainsKey("error")) return false;
            if (path == "/data/version.json")
                return root["version"] is JsonValue version && version.TryGetValue<string>(out var v) && Regex.IsMatch(v, @"^\d+\.\d+(?:\.\d+)?$");
            if (path.Contains("/chs/char/"))
                return root["info"] is JsonObject && root["ascension"] is JsonObject && root["skills"] is JsonObject;
            return root.Any(e => Regex.IsMatch(e.Key, @"^\d+$") && e.Value is JsonObject);
        }
        var result = await _resourceCache.ReadAsync(LunarisHttp, path.TrimStart('/'), file, mode, TimeSpan.FromHours(24), Valid);
        return new JsonObject { ["data"] = JsonNode.Parse(result.Content), ["source"] = result.Source, ["hash"] = result.Hash, ["error"] = result.Error };
    }

    private static readonly HttpClient ReleaseHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    private async Task<JsonObject> FetchReleaseSourceAsync(JsonObject? data)
    {
        var key = data?["source"]?.GetValue<string>() ?? "";
        var url = key switch
        {
            "banners" => "https://raw.githubusercontent.com/SnapHutaoRemasteringProject/Snap.Metadata/main/Genshin/CHS/GachaEvent.json",
            "characters" => "https://www.gachatracker.app/games/genshin/characters/",
            "weapons" => "https://www.gachatracker.app/games/genshin/weapons/",
            _ => throw new InvalidOperationException("发布时间数据来源无效。")
        };
        var file = Path.Combine(_dataDir, "ReleaseCache", key + ".txt");
        var mode = data?["mode"]?.GetValue<string>() ?? (data?["force"]?.GetValue<bool>() == true ? "check" : "normal");
        bool Valid(string content)
        {
            if (key == "banners") return JsonNode.Parse(content) is JsonArray { Count: > 0 };
            return content.Contains("Release Date", StringComparison.OrdinalIgnoreCase)
                && content.Contains("<table", StringComparison.OrdinalIgnoreCase);
        }
        var result = await _resourceCache.ReadAsync(ReleaseHttp, url, file, mode, TimeSpan.FromHours(12), Valid);
        return new JsonObject { ["content"] = result.Content, ["source"] = result.Source, ["hash"] = result.Hash, ["error"] = result.Error };
    }

    private async Task<bool> SaveInventoryDiagnosticsAsync(JsonObject? data, bool experience = false)
    {
        if (data?["report"] is not JsonObject report || report["cases"] is not JsonArray)
            throw new InvalidDataException("材料诊断格式错误。");
        var json = report.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        if (Encoding.UTF8.GetByteCount(json) > 16 * 1024 * 1024)
            throw new InvalidDataException("材料诊断文件过大。");
        Directory.CreateDirectory(_dataDir);
        var file = Path.Combine(_dataDir, experience ? "experience-diagnostics.json" : "inventory-diagnostics.json");
        await File.WriteAllTextAsync(file + ".tmp", json);
        File.Move(file + ".tmp", file, true);
        return true;
    }

    private bool ExportState(JsonObject? data)
    {
        var json = data?["state"]?.ToJsonString(new JsonSerializerOptions { WriteIndented = true })
            ?? throw new InvalidOperationException("缺少可导出的规划数据。");
        var dialog = new SaveFileDialog { FileName = "原神养成规划.json", Filter = "JSON 文件 (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return false;
        File.WriteAllText(dialog.FileName, json);
        return true;
    }

    private async Task<JsonNode?> ImportStateAsync()
    {
        var dialog = new OpenFileDialog { Filter = "JSON 文件 (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return null;
        var info = new FileInfo(dialog.FileName);
        if (info.Length > 8 * 1024 * 1024) throw new InvalidDataException("文件过大。");
        var json = await File.ReadAllTextAsync(dialog.FileName);
        var node = JsonNode.Parse(json);
        return node is JsonObject ? node : throw new InvalidDataException("配置数据格式错误。");
    }
}
