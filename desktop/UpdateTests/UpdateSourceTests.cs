using GenshinPlanner;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text;

internal static class UpdateSourceTests
{
    private const string Repo = "shmilyfuu/genshin-material-planner";
    private const string Project = "genshin-material-planner";
    private const string Mirror = "https://cnb.cool/ethanshmily/github-mirror/-/releases/download/";
    private const string Tag = "desktop-v0.6.4";
    private const string FileName = "GenshinPlanner-WebView2-v0.6.4-win-x64.zip";
    private static readonly string Digest = new string('a',64);
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static object[] Assets(bool mirror, bool validDigest = true) => new[] { FileName, FileName + ".sha256" }.Select(name => (object)new
    {
        name, size = name.EndsWith(".sha256") ? 66L : 123L,
        digest = validDigest ? "sha256:" + Digest : "invalid",
        browser_download_url = mirror ? "https://invalid.example/ignored" : $"https://github.com/{Repo}/releases/download/{Tag}/{name}"
    }).ToArray();
    private static object Release(bool mirror, bool validDigest = true) => new
    {
        tag_name = mirror ? Project + "-v0.6.4" : Tag, draft = false, prerelease = false,
        body = "Release notes", assets = Assets(mirror,validDigest)
    };
    private static object Manifest(bool validDigest = true, string project = Project) => new
    {
        schema = 1, project, releases = new object[] { Release(true,validDigest),
            new { tag_name = Project + "-v9.0.0.1", draft = false, prerelease = true, assets = Assets(true) },
            new { tag_name = Project + "-v9.1.0", draft = true, prerelease = false, assets = Assets(true) },
            new { tag_name = "game-launcher-v9.0.0", draft = false, prerelease = false, assets = Assets(true) } }
    };
    private static object TestRelease(bool mirror, string version = "0.6.4.3", bool prerelease = true, bool draft = false)
    {
        var tag = "desktop-v" + version;
        var file = $"GenshinPlanner-WebView2-v{version}-test-win-x64.zip";
        return new
        {
            tag_name = mirror ? Project + "-v" + version : tag, draft, prerelease,
            download_tag = mirror ? Project + "-test" : null,
            assets = new[] { file, file + ".sha256" }.Select(name => new
            {
                name, size = name.EndsWith(".sha256") ? 66L : 123L,
                digest = "sha256:" + Digest,
                browser_download_url = $"https://github.com/{Repo}/releases/download/{tag}/{name}"
            }).ToArray()
        };
    }
    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
    { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    private sealed class Handler(Func<Uri, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(send(request.RequestUri!));
    }
    internal static async Task RunAsync()
    {
        var slow = new UpdateHost.DownloadSpeedMonitor();
        Require(!slow.Observe(100,19,60_000_000),"Slow prompt fired before measurement window");
        Require(slow.Observe(2_000_000,20,60_000_000),"Persistent slow download not detected");
        Require(!slow.Observe(3_000_000,40,60_000_000),"Slow prompt repeated");
        var fast = new UpdateHost.DownloadSpeedMonitor();
        Require(!fast.Observe(25_000_000,20,60_000_000),"10 Mbps threshold triggered prompt");
        Require(fast.Observe(26_000_000,40,60_000_000),"New slow interval not detected");
        var moderate = new UpdateHost.DownloadSpeedMonitor();
        Require(moderate.Observe(20_000_000,20,60_000_000),"1 MB/s download with substantial remaining time must trigger prompt");
        var nearlyFinished = new UpdateHost.DownloadSpeedMonitor();
        Require(!nearlyFinished.Observe(20_000_000,20,35_000_000),"Nearly finished download should not trigger prompt");
        var nearEnd = new UpdateHost.DownloadSpeedMonitor();
        Require(!nearEnd.Observe(2_000_000,20,3_000_000),"Short remaining download triggered prompt");
        var current = new Version(0,6,2);
        var calls = new List<string>();
        using (var http = new HttpClient(new Handler(uri => {calls.Add(uri.Host);return Json(new[] { Release(false) });})))
        {
            var release = await UpdateHost.CheckSourcesAsync(http,current);
            Require(release is { CNB: false } && release.Version == new Version(0,6,4),"GitHub must be preferred");
            Require(calls.SequenceEqual(new[]{"api.github.com"}),"Mirror queried after GitHub success");
            calls.Clear();
            release=await UpdateHost.CheckSourcesAsync(http,new Version(0,6,4));
            Require(release is null && calls.SequenceEqual(new[]{"api.github.com"}),"Up-to-date GitHub must stop check");
        }
        calls.Clear();
        using (var http=new HttpClient(new Handler(uri=>{
            calls.Add(uri.Host);
            if(uri.Host=="api.github.com")throw new TaskCanceledException("simulated timeout");
            Require(uri.AbsoluteUri==Mirror+"manifests/"+Project+".json","Unexpected manifest URL");
            return Json(Manifest());
        })))
        {
            var release=await UpdateHost.CheckSourcesAsync(http,current);
            Require(release is { CNB:true } && release.Version==new Version(0,6,4),"Timeout fallback failed");
            Require(release!.ZipUrl==Mirror+Project+"/"+FileName && release.Digest==Digest && release.HashDigest==Digest,"Mirror asset validation failed");
            Require(calls.SequenceEqual(new[]{"api.github.com","cnb.cool"}),"Unexpected source order");
        }
        using(var http=new HttpClient(new Handler(_=>Json(Manifest()))))
        {
            var release=await UpdateHost.FindReleaseAsync(http,true,current,new Version(0,6,4));
            Require(release is {CNB:true},"Exact fallback failed");
            Require(await UpdateHost.FindReleaseAsync(http,true,new Version(0,6,4)) is null,"Drafts and prereleases must be ignored");
            bool rejected=false;
            try{await UpdateHost.FindReleaseAsync(http,true,current,new Version(0,6,5));}
            catch(InvalidDataException){rejected=true;}
            Require(rejected,"Wrong fallback version accepted");
        }
        calls.Clear();
        using (var http = new HttpClient(new Handler(uri =>
        {
            calls.Add(uri.Host);
            if (uri.Host == "cnb.cool") return Json(new { schema = 1, project = Project, releases = new[] { Release(true), TestRelease(true), TestRelease(true,"9.0.0.1",draft:true), TestRelease(true,"8.0.0.1",prerelease:false) } });
            return Json(new[] { Release(false), TestRelease(false) });
        })))
        {
            var release = await UpdateHost.CheckSourcesAsync(http,current,preferCnb:true);
            Require(release is {CNB:true} && release.Version == new Version(0,6,4),"Default channel must ignore tests");
            Require(calls.SequenceEqual(new[]{"cnb.cool"}),"CNB preference ignored");
            release = await UpdateHost.CheckSourcesAsync(http,current,preferCnb:true,acceptTests:true);
            Require(release is {CNB:true} && release.Version == new Version(0,6,4,3),"CNB test selection failed");
            Require(release!.ZipUrl == Mirror + Project + "-test/GenshinPlanner-WebView2-v0.6.4.3-test-win-x64.zip","Test asset URL incorrect");
            release = await UpdateHost.CheckSourcesAsync(http,current,acceptTests:true);
            Require(release is {CNB:false} && release.Version == new Version(0,6,4,3),"GitHub test selection failed");
            release = await UpdateHost.FindReleaseAsync(http,true,current,new Version(0,6,4,3),acceptTests:true);
            Require(release is {CNB:true} && release.Version == new Version(0,6,4,3),"Exact test fallback failed");
            Require(await UpdateHost.CheckSourcesAsync(http,new Version(0,6,4,3),preferCnb:true,acceptTests:true) is null,"Current test offered again");
        }
        calls.Clear();
        using (var http = new HttpClient(new Handler(uri =>
        {
            calls.Add(uri.Host);
            if (uri.Host == "cnb.cool") throw new TaskCanceledException("CNB timeout");
            return Json(new[] { Release(false), TestRelease(false) });
        })))
        {
            var release = await UpdateHost.CheckSourcesAsync(http,current,preferCnb:true,acceptTests:true);
            Require(release is {CNB:false} && release.Version == new Version(0,6,4,3),"CNB preferred fallback to GitHub failed");
            Require(calls.SequenceEqual(new[]{"cnb.cool","api.github.com"}),"Reverse source order incorrect");
        }
        foreach(var invalid in new[]{Manifest(false),Manifest(true,"wrong-project")})
        {
            using var http=new HttpClient(new Handler(_=>Json(invalid)));
            bool rejected=false;
            try{await UpdateHost.FindReleaseAsync(http,true,current);}
            catch(InvalidDataException){rejected=true;}
            Require(rejected,"Invalid manifest accepted");
        }
        using(var http=new HttpClient(new Handler(_=>new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))))
        {
            bool failed=false;
            try{await UpdateHost.CheckSourcesAsync(http,current);}
            catch(InvalidOperationException e){failed=e.Message.Contains("GitHub")&&e.Message.Contains("CNB");}
            Require(failed,"Both source failures must be reported");
        }
    }
}
