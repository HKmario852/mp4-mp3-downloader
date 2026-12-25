using Omni.Core;
using Xunit;
namespace Omni.Tests;

public sealed class ChannelTests
{
    const string Url = "https://www.youtube.com/@Example/videos";
    static string Id(int n) => "vid" + n.ToString("D8");
    static string Line(int n, string extra = "") => $$"""{"id":"{{Id(n)}}","title":"影片 {{n}}","duration":10,"playlist_channel":"Example / 頻道"{{extra}}}""";

    /// <summary>An engine whose yt-dlp is a function: lists the given lines per tab and writes a small file per download.</summary>
    sealed class Rig : IAsyncDisposable
    {
        public readonly string Dir = Path.Combine(Path.GetTempPath(), "omni-channel-" + Guid.NewGuid());
        public readonly Dictionary<string, string[]> Tabs = new() { ["videos"] = [Line(1), Line(2), Line(3)], ["shorts"] = [Line(9)] };
        public readonly List<string> Notes = [], Downloads = []; public readonly List<string[]> Calls = [];
        public Func<string, string?> Fail = _ => null; public TaskCompletionSource? Hold; public int Peak; int active;
        public Downloader Engine; public Preferences Saved;
        public Rig(Action<Preferences>? settings = null)
        {
            Directory.CreateDirectory(Dir); foreach (var f in new[] { "yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe" }) File.WriteAllText(Path.Combine(Dir, f), "");
            var store = new Store(Path.Combine(Dir, "db")); Saved = store.Preferences(); Saved.DownloadDirectory = Path.Combine(Dir, "out"); Saved.AutoRetry = false; settings?.Invoke(Saved); store.SavePreferences(Saved);
            Engine = Open();
        }
        public Store Store => new(Path.Combine(Dir, "db"));
        Downloader Open() { var e = new Downloader(Store, Dir, Path.Combine(Dir, "work")) { RunTool = Run, ChannelSpacing = TimeSpan.Zero }; e.Notify += n => { lock (Notes) Notes.Add(n); }; return e; }
        public async Task Restart() { await Engine.DisposeAsync(); Engine = Open(); }
        async Task<string> Run(string exe, IEnumerable<string> arguments, Action<string>? line, CancellationToken ct)
        {
            var args = arguments.ToArray(); var url = args[^1]; lock (Calls) Calls.Add(args);
            if (args.Contains("--flat-playlist"))
            {
                if (!Tabs.TryGetValue(url[(url.LastIndexOf('/') + 1)..], out var lines)) throw new DownloadException("x", "ERROR: [youtube:tab] @Example: This channel does not have a streams tab");
                foreach (var l in lines) line!(l); return "";
            }
            var id = ChannelPage.VideoId(url)!;
            if (args.Contains("--dump-single-json")) return $$"""{"title":"影片 {{id}}","duration":10}""";
            int now = Interlocked.Increment(ref active); lock (Calls) Peak = Math.Max(Peak, now);
            try
            {
                if (Hold is not null) await Hold.Task.WaitAsync(ct); else await Task.Delay(30, ct);
                if (Fail(id) is { } stderr) throw new DownloadException(ProcessRunner.Diagnose(stderr), stderr);
                var output = args[Array.IndexOf(args, "-o") + 1].Replace("%(ext)s", "mp4"); await File.WriteAllTextAsync(output, id, ct); lock (Downloads) Downloads.Add(id); return "";
            }
            finally { Interlocked.Decrement(ref active); }
        }
        public async Task<ChannelReply> Ask(ChannelQuery q, string? requestId = null)
        {
            var ack = await Engine.Accept(new(requestId ?? Guid.NewGuid().ToString(), Url, "channel", Channel: q));
            Assert.True(ack.Ok, ack.Error); return ack.Channel!;
        }
        public async Task<ChannelReply> List(bool refresh = false)
        {
            var r = await Ask(new("list", Refresh: refresh)); await Until(() => (r = Ask(new("list", r.Listing)).Result).Tabs.All(t => t.Done)); return r;
        }
        public async ValueTask DisposeAsync() { Hold?.TrySetResult(); await Engine.DisposeAsync(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(Dir, true); }
    }
    static async Task Until(Func<bool> done, int seconds = 15) { var end = DateTime.UtcNow.AddSeconds(seconds); while (!done()) { Assert.True(DateTime.UtcNow < end, "timed out"); await Task.Delay(25); } }
    static string[] Ids(params int[] n) => n.Select(Id).ToArray();

    [Theory]
    [InlineData("https://www.youtube.com/@Example", "https://www.youtube.com/@example")]
    [InlineData("https://www.youtube.com/@Example/shorts?view=0", "https://www.youtube.com/@example")]
    [InlineData("https://m.youtube.com/channel/UCSMOQeBJ2RAnuFungnQOxLg/streams", "https://www.youtube.com/channel/UCSMOQeBJ2RAnuFungnQOxLg")]
    [InlineData("https://www.youtube.com/c/Name/videos", "https://www.youtube.com/c/name")]
    [InlineData("https://www.youtube.com/user/Name", "https://www.youtube.com/user/name")]
    public void ChannelAddressesShareOneKey(string url, string key) => Assert.Equal(key, ChannelPage.Key(url));
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=aqz-KE-bpKQ")]
    [InlineData("https://www.youtube.com/playlist?list=PL1")]
    [InlineData("https://www.youtube.com/channel/short")]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://example.com/@Example")]
    [InlineData("http://www.youtube.com/@Example")]
    public void OtherPagesAreNotChannels(string url) => Assert.Throws<ArgumentException>(() => ChannelPage.Key(url));
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=aqz-KE-bpKQ&list=PL1&index=2", "aqz-KE-bpKQ")]
    [InlineData("https://www.youtube.com/shorts/aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://youtu.be/aqz-KE-bpKQ?t=3", "aqz-KE-bpKQ")]
    [InlineData("https://www.youtube.com/live/aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://www.youtube.com/playlist?list=PL1", null)]
    [InlineData("https://x.com/a/status/12345678901", null)]
    public void FindsTheVideoInEveryAddressForm(string url, string? id) => Assert.Equal(id, ChannelPage.VideoId(url));
    [Theory]
    [InlineData("ERROR: [youtube] x: Sign in to confirm you’re not a bot. Use --cookies-from-browser or --cookies", true)]
    [InlineData("ERROR: HTTP Error 429: Too Many Requests", true)]
    [InlineData("This content isn't available, try again later. The current session has been rate-limited by YouTube for up to an hour.", true)]
    [InlineData("ERROR: Sign in to confirm your age. This video may be inappropriate", false)]
    [InlineData("ERROR: Join this channel to get access to members-only content like this video", false)]
    [InlineData("ERROR: Video unavailable. This video is private", false)]
    public void OnlyConnectionLimitsStopABatch(string stderr, bool stops) => Assert.Equal(stops, ChannelPage.Throttled(stderr));
    [Fact] public void MembersOnlyVideosSaySo() => Assert.Contains("會員", ProcessRunner.Diagnose("ERROR: Join this channel to get access to members-only content like this video"));
    [Fact] public void RequestsAreChecked()
    {
        IntakeRequest R(ChannelQuery? q, string url = Url, List<BrowserCookie>? cookies = null) => new(Guid.NewGuid().ToString(), url, "channel", cookies, Channel: q);
        Validation.Request(R(new("list")));
        foreach (var bad in new[] { R(null), R(new("other")), R(new("start", Format: "mp4")), R(new("start", Format: "avi", Ids: Ids(1))), R(new("start", Format: "mp4", Ids: ["--exec=calc"])), R(new("start", Format: "mp4", Ids: Enumerable.Range(0, ChannelPage.MaxStart + 1).Select(Id).ToArray())), R(new("list"), "https://www.youtube.com/watch?v=aqz-KE-bpKQ"), R(new("list"), Url, [new("SID", "x", ".youtube.com", "/", true, true, false, null)]) })
            Assert.Throws<ArgumentException>(() => Validation.Request(bad));
    }

    [Fact] public async Task ListsEveryTabAndTreatsAMissingTabAsEmpty()
    {
        await using var rig = new Rig(); rig.Tabs["videos"] = [Line(1), "noise", Line(1), Line(2, ",\"live_status\":\"is_upcoming\""), Line(3, ",\"availability\":\"subscriber_only\"")];
        var r = await rig.List();
        Assert.Equal("Example / 頻道", r.Name); Assert.EndsWith("Example   頻道", r.Mp4Directory);
        Assert.Equal([3, 1, 0], r.Tabs.Select(t => t.Count)); Assert.All(r.Tabs, t => Assert.Null(t.Error));
        Assert.Equal([null, "upcoming", "members"], r.Items.Where(i => i.Tab == "videos").Select(i => i.Block));
        Assert.All(rig.Calls, c => Assert.DoesNotContain("--cookies", c));
        Assert.Equal(4, (await rig.Ask(new("list", r.Listing, 0))).Next); Assert.Empty((await rig.Ask(new("list", r.Listing, 4))).Items);
    }
    [Fact] public async Task AFailedListingShowsWhyAndIsReadAgain()
    {
        await using var rig = new Rig(); var run = rig.Engine.RunTool; bool limited = true;
        rig.Engine.RunTool = (exe, args, line, ct) => limited && args.Last().EndsWith("/videos") ? throw new DownloadException("x", "ERROR: HTTP Error 429: Too Many Requests") : run(exe, args, line, ct);
        var r = await rig.List(); Assert.Equal(ChannelPage.ThrottledText, r.Tabs[0].Error); Assert.Null(r.Tabs[1].Error);
        Assert.Equal(r.Listing, (await rig.Ask(new("list", r.Listing, 1))).Listing); limited = false;
        var second = await rig.List(); Assert.NotEqual(r.Listing, second.Listing); Assert.Equal(3, second.Tabs[0].Count); Assert.Equal(second.Listing, (await rig.List()).Listing);
        Assert.NotEqual(second.Listing, (await rig.List(true)).Listing);
    }
    [Fact] public async Task LargeChannelsArriveInPartsThatFitOneMessage()
    {
        await using var rig = new Rig(); rig.Tabs["shorts"] = [Line(5000)]; rig.Tabs["videos"] = Enumerable.Range(1, 3000).Select(n => Line(n).Replace("影片", new string('影', 90))).ToArray();
        var r = await rig.List(); var seen = new HashSet<string>(); int parts = 0;
        for (r = await rig.Ask(new("list", r.Listing, 0)); r.Items.Length > 0; r = await rig.Ask(new("list", r.Listing, r.Next)), parts++)
        { foreach (var i in r.Items) Assert.True(seen.Add(i.Id)); Assert.True(System.Text.Encoding.UTF8.GetByteCount(Json.Encode(new IntakeAck(true, "", "", Channel: r))) < Ipc.MaxBytes); }
        Assert.Equal(3001, seen.Count); Assert.True(parts > 1);
    }
    [Fact] public async Task DownloadsIntoTheChannelFolderOnceAndRemembersAfterRestartAndClearedHistory()
    {
        await using var rig = new Rig(); await rig.List();
        var request = Guid.NewGuid().ToString(); var start = new ChannelQuery("start", Format: "mp4", Ids: Ids(1, 2));
        Assert.Equal(2, (await rig.Ask(start, request)).Added); Assert.Equal(0, (await rig.Ask(start, request)).Added);
        await Until(() => rig.Engine.Jobs.All(j => j.State == JobState.Completed));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(rig.Dir, "out", "Example   頻道"), "*.mp4").Length);
        await Until(() => rig.Notes.Any(n => n.StartsWith("頻道下載完成"))); await Task.Delay(500);
        Assert.Equal(2, rig.Notes.Count); // added + finished, never one per video

        rig.Store.ClearHistory(rig.Engine.Jobs.Select(j => j.Id).ToArray()); await rig.Restart();
        var r = await rig.List(); Assert.Equal(["done", "done", null], r.Items.Where(i => i.Tab == "videos").Select(i => i.Mp4)); Assert.All(r.Items, i => Assert.Null(i.Mp3));
        r = await rig.Ask(new("start", Format: "mp4", Ids: Ids(1, 2, 3))); Assert.Equal((1, 2), (r.Added, r.Skipped));
        await Until(() => rig.Engine.Jobs.All(j => j.State == JobState.Completed)); Assert.Equal(1, rig.Downloads.Count(d => d == Id(1)));
        Assert.Equal(1, (await rig.Ask(new("start", Format: "mp4", Ids: Ids(1), Again: Ids(1)))).Added); // ticked by hand
        await Until(() => rig.Downloads.Count(d => d == Id(1)) == 2);
    }
    [Fact] public async Task VideosDownloadedOneByOneCountAsDownloaded()
    {
        await using var rig = new Rig(); await rig.Engine.Accept(new(Guid.NewGuid().ToString(), "https://www.youtube.com/shorts/" + Id(9), "mp4"));
        await Until(() => rig.Engine.Jobs.All(j => j.State == JobState.Completed)); Assert.Equal("done", (await rig.List()).Items.Single(i => i.Id == Id(9)).Mp4);
    }
    [Fact] public async Task BatchesThatRunTogetherShareOneProgress()
    {
        await using var rig = new Rig(); await rig.List(); rig.Engine.ChannelSpacing = TimeSpan.FromMilliseconds(600); ChannelBatch b = null!;
        await rig.Ask(new("start", Format: "mp4", Ids: Ids(1))); await rig.Ask(new("start", Format: "mp4", Ids: Ids(2, 3)));
        await Until(() => { b = rig.Ask(new("list", From: -1)).Result.Batch!; Assert.Equal(3, b.Total); return b.Done == 3; });
        Assert.Equal(Ids(1, 2, 3), b.Mp4.Done.Order()); Assert.Empty(b.Mp3.Done);
        await Task.Delay(50); await rig.Ask(new("start", Format: "mp4", Ids: Ids(9))); await Until(() => (b = rig.Ask(new("list", From: -1)).Result.Batch!).Done == b.Total); Assert.Equal(1, b.Total);
    }
    [Fact] public async Task RateLimitPausesTheRestWithAReasonAndCanContinue()
    {
        await using var rig = new Rig(); rig.Tabs["videos"] = Enumerable.Range(1, 12).Select(n => Line(n)).ToArray(); await rig.List();
        bool limited = true; rig.Fail = _ => limited ? "ERROR: Sign in to confirm you’re not a bot" : null;
        await rig.Ask(new("start", Format: "mp4", Ids: Enumerable.Range(1, 12).Select(Id).ToArray()));
        await Until(() => rig.Engine.Jobs.All(j => j.State == JobState.Paused)); var batch = (await rig.Ask(new("list", From: -1))).Batch!;
        Assert.Equal((12, 0, 12), (batch.Total, batch.Failed, batch.Paused)); Assert.Equal(ChannelPage.ThrottledText, batch.Stopped); Assert.Single(rig.Notes, n => n.StartsWith("頻道下載已暫停"));
        limited = false; await rig.Restart(); rig.Engine.ChannelSpacing = TimeSpan.Zero; await rig.Ask(new("resume"));
        await Until(() => rig.Engine.Jobs.All(j => j.State == JobState.Completed)); Assert.Null((await rig.Ask(new("list", From: -1))).Batch!.Stopped);
    }
    [Fact] public async Task OneBadVideoFailsAloneButFiveInARowStopTheBatch()
    {
        await using var rig = new Rig(); rig.Tabs["videos"] = Enumerable.Range(1, 12).Select(n => Line(n)).ToArray(); await rig.List();
        rig.Fail = id => id == Id(1) ? "ERROR: Video unavailable" : null; await rig.Ask(new("start", Format: "mp4", Ids: Ids(1, 2, 3)));
        await Until(() => rig.Notes.Any(n => n.Contains("含 1 個失敗項目"))); var b = (await rig.Ask(new("list", From: -1))).Batch!; Assert.Equal(Id(1), Assert.Single(b.Failures).Id); Assert.Null(b.Stopped);
        rig.Fail = _ => "ERROR: network down"; await rig.Ask(new("start", Format: "mp4", Ids: Enumerable.Range(4, 9).Select(Id).ToArray()));
        await Until(() => rig.Engine.Jobs.Any(j => j.State == JobState.Paused) && !rig.Engine.Jobs.Any(j => j.State is JobState.Queued or JobState.Analyzing or JobState.Downloading));
        b = (await rig.Ask(new("list", From: -1))).Batch!; Assert.InRange(b.Failed, 5, 6); Assert.Contains("連續 5 條", b.Stopped);
        rig.Fail = _ => null; await rig.Ask(new("resume")); await rig.Ask(new("retry")); await Until(() => rig.Engine.Jobs.All(j => j.State == JobState.Completed));
    }
    [Fact] public async Task PacesChannelVideosAndLeavesRoomForOtherDownloads()
    {
        await using var rig = new Rig(); rig.Tabs["videos"] = Enumerable.Range(1, 8).Select(n => Line(n)).ToArray(); await rig.List(); rig.Hold = new();
        await rig.Ask(new("start", Format: "mp4", Ids: Enumerable.Range(1, 8).Select(Id).ToArray())); await Until(() => rig.Peak == 2);
        await rig.Engine.Accept(new(Guid.NewGuid().ToString(), ChannelPage.VideoUrl(Id(50)), "mp4")); await Until(() => rig.Peak == 3); await Task.Delay(700); Assert.Equal(3, rig.Peak);
        await rig.Ask(new("pause")); await Until(() => rig.Engine.Jobs.Count(j => j.State == JobState.Paused) == 8);
        rig.Engine.ChannelSpacing = TimeSpan.FromMinutes(1); rig.Hold.SetResult(); await rig.Ask(new("resume")); await Task.Delay(900); Assert.True(rig.Engine.Jobs.Count(j => j.GroupId is not null && j.State == JobState.Queued) >= 7);
    }
    [Fact] public async Task ABatchNeverSignsInOrAsks()
    {
        await using var rig = new Rig(p => { p.DuplicateAction = "ask"; p.Mp3MetadataMode = "before"; });
        var cookies = Path.Combine(rig.Dir, "exported.txt"); File.WriteAllText(cookies, "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t0\tSID\tx\n"); var p = rig.Engine.Settings; p.CookieFile = cookies; rig.Engine.SaveSettings(p);
        int opened = 0; rig.Engine.Completed += _ => opened++; await rig.List(); await rig.Ask(new("start", Format: "mp4", Ids: Ids(1)));
        await Until(() => rig.Engine.Jobs.Single().State == JobState.Completed); Assert.Equal(0, opened);
        Assert.All(rig.Calls, c => Assert.DoesNotContain("--cookies", c)); var o = rig.Engine.Jobs.Single().Options!; Assert.Equal(("rename", "after"), (o.DuplicateAction, o.Mp3MetadataMode));
    }
    [Fact] public async Task StartingAThousandVideosIsQuick()
    {
        await using var rig = new Rig(); rig.Tabs["videos"] = Enumerable.Range(1, 1200).Select(n => Line(n)).ToArray(); await rig.List(); rig.Hold = new();
        var watch = System.Diagnostics.Stopwatch.StartNew(); await rig.Ask(new("start", Format: "mp4", Ids: Enumerable.Range(1, 1200).Select(Id).ToArray())); Assert.True(watch.Elapsed.TotalSeconds < 5, watch.Elapsed.ToString());
        watch.Restart(); await rig.Ask(new("pause")); await Until(() => rig.Engine.Jobs.All(j => j.State == JobState.Paused)); Assert.True(watch.Elapsed.TotalSeconds < 5, watch.Elapsed.ToString());
        watch.Restart(); rig.Store.Load(true); Assert.True(watch.Elapsed.TotalSeconds < 2, watch.Elapsed.ToString());
    }
}
