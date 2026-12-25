using System.Reflection;
using System.Text.Json;
namespace Omni.Core;

// Whole-channel downloads: the extension's panel lists a channel, then queues the ticked videos as one group.
public sealed partial class Downloader
{
    sealed class Listing(string key, CancellationToken lifetime)
    {
        public readonly string Id = Guid.NewGuid().ToString("N"), Key = key;
        public readonly DateTimeOffset At = DateTimeOffset.UtcNow;
        public readonly CancellationTokenSource Stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        public readonly List<ChannelItem> Items = [];
        public readonly HashSet<string> Seen = [];
        public readonly Dictionary<string, (bool Done, string? Error)> Tabs = ChannelPage.Tabs.ToDictionary(t => t, _ => (false, (string?)null));
        public string Name = "";
        public Task Work = Task.CompletedTask;
    }
    const int ReplyBytes = 120_000, ReplyIds = 1500; // with the progress, a reply stays under Ipc.MaxBytes
    static readonly TimeSpan ListingAge = TimeSpan.FromMinutes(30);
    readonly List<Listing> listings = [];
    readonly Dictionary<string, int> failuresInARow = [];
    DateTimeOffset lastChannelStart = DateTimeOffset.MinValue;
    /// <summary>Runs yt-dlp. Tests replace it.</summary>
    public Func<string, IEnumerable<string>, Action<string>?, CancellationToken, Task<string>> RunTool { get; set; } = ProcessRunner.Run;
    /// <summary>Time between two starts of channel videos. Tests shorten it.</summary>
    public TimeSpan ChannelSpacing { get; set; } = ChannelPage.Spacing;
    static string AppVersion => (Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0)).ToString(3);

    IntakeAck AcceptChannel(IntakeRequest request)
    {
        var q = request.Channel!; int added = 0, skipped = 0;
        try
        {
            var key = ChannelPage.Key(request.Url);
            switch (q.Action)
            {
                case "start": (added, skipped) = StartChannel(request, key); break;
                case "pause": foreach (var g in ChannelGroups(key)) _ = PauseGroup(g.Id); break;
                case "resume": case "retry": foreach (var g in ChannelGroups(key)) ResumeGroup(g.Id, q.Action == "retry"); break;
            }
            var listing = q.Action == "list" && q.From >= 0 ? OpenListing(request.Url, key, q) : FindListing(key);
            return new(true, request.RequestId, "Channel", Channel: Reply(listing, key, q, added, skipped));
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return new(false, request.RequestId, "Error", e.Message); }
    }
    Listing? FindListing(string key) { lock (listings) return listings.LastOrDefault(l => l.Key == key); }
    Listing OpenListing(string url, string key, ChannelQuery q)
    {
        if (!ToolsReady) throw new IOException("缺少 yt-dlp.exe、ffmpeg.exe 或 ffprobe.exe，請重新安裝 Omni");
        lock (listings)
        {
            var old = listings.LastOrDefault(l => l.Key == key);
            // A panel that is still reading keeps its listing; a new panel does not reuse one that failed.
            if (old is not null && !q.Refresh && (q.Listing == old.Id || DateTimeOffset.UtcNow - old.At < ListingAge && !Failed(old))) return old;
            foreach (var l in listings.Where(l => l == old || listings.Count >= 5 && l == listings[0]).ToArray()) { l.Stop.Cancel(); listings.Remove(l); }
            var listing = new Listing(key, lifetime.Token); listings.Add(listing);
            var channel = ChannelPage.Base(url);
            listing.Work = Task.WhenAll(ChannelPage.Tabs.Select(tab => Task.Run(() => ListTab(listing, channel, tab))));
            return listing;
        }
    }
    static bool Failed(Listing l) { lock (l.Items) return l.Tabs.Values.Any(t => t.Error is not null); }
    async Task ListTab(Listing listing, string channel, string tab)
    {
        string? error = null;
        try
        {
            // One JSON line per video, printed while the channel is still being read. Never signs in.
            await RunTool(YtDlp.ExecutablePath, new[] { "--ignore-config", "--flat-playlist", "--lazy-playlist", "--no-warnings", "--print", "%(.{id,title,duration,live_status,availability,playlist_channel,playlist_uploader})j", "--cache-dir", Path.Combine(workDir, "network-cache") }
                .Concat(DownloadOptions.Network(Settings)).Concat(["--", channel + "/" + tab]), line => AddListed(listing, tab, line), listing.Stop.Token);
        }
        catch (OperationCanceledException) { error = "已取消"; }
        catch (DownloadException e) { error = ChannelPage.HasNoTab(e.Stderr) ? null : ChannelPage.Throttled(e.Stderr) ? ChannelPage.ThrottledText : e.Message; }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { error = e.Message; }
        lock (listing.Items) listing.Tabs[tab] = (true, error);
    }
    static void AddListed(Listing listing, string tab, string line)
    {
        if (!line.StartsWith('{')) return;
        try
        {
            using var doc = JsonDocument.Parse(line); var v = doc.RootElement;
            string Text(string name) => v.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";
            var id = Text("id"); if (!ChannelPage.IsVideoId(id)) return;
            var title = Text("title") is { Length: > 0 } t ? t.Length > 300 ? t[..300] : t : id;
            var block = Text("live_status") switch { "is_live" => "live", "is_upcoming" => "upcoming", _ => Text("availability") is "subscriber_only" or "premium_only" ? "members" : null };
            var name = Text("playlist_channel") is { Length: > 0 } c ? c : Text("playlist_uploader");
            var item = new ChannelItem(id, title, tab, v.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : null, block, null, null);
            lock (listing.Items) { if (name.Length > 0) listing.Name = name; if (listing.Seen.Add(id)) listing.Items.Add(item); }
        }
        catch (JsonException) { /* A line that is not a video. */ }
    }

    static string? ChannelState(DownloadJob j) => j.State switch { JobState.Completed => "done", JobState.Failed => "failed", JobState.Cancelled => null, _ => "queue" };
    /// <summary>What Omni already has of every video, by id and format. The history keeps cleared records too, so
    /// clearing the history or restarting never makes a video look new.</summary>
    Dictionary<(string Id, DownloadMode Mode), string> KnownVideos()
    {
        static int Rank(string s) => s switch { "queue" => 2, "done" => 1, _ => 0 };
        var known = new Dictionary<(string, DownloadMode), string>();
        foreach (var j in Jobs)
        {
            if (j.IsGroupRoot || ChannelState(j) is not { } state || ChannelPage.VideoId(j.Url) is not { } id) continue;
            if (!known.TryGetValue((id, j.Mode), out var old) || Rank(state) > Rank(old)) known[(id, j.Mode)] = state;
        }
        return known;
    }
    ChannelReply Reply(Listing? listing, string key, ChannelQuery q, int added, int skipped)
    {
        var items = new List<ChannelItem>(); int next = 0; string name = ""; ChannelTab[] tabs = [];
        if (listing is not null) lock (listing.Items)
        {
            name = listing.Name;
            tabs = ChannelPage.Tabs.Select(t => new ChannelTab(t, listing.Items.Count(i => i.Tab == t), listing.Tabs[t].Done, listing.Tabs[t].Error)).ToArray();
            if (q.From >= 0)
            {
                var known = KnownVideos(); int bytes = 0;
                for (next = q.Listing == listing.Id ? Math.Min(q.From, listing.Items.Count) : 0; next < listing.Items.Count && bytes < ReplyBytes; next++)
                {
                    var item = listing.Items[next] with { Mp4 = known.GetValueOrDefault((listing.Items[next].Id, DownloadMode.Mp4)), Mp3 = known.GetValueOrDefault((listing.Items[next].Id, DownloadMode.Mp3)) };
                    items.Add(item); bytes += Json.Encode(item).Length + 1; // escaped to ASCII, so characters are bytes
                }
            }
        }
        var p = Settings; var folder = name.Length > 0 ? Validation.SafeName(name) : "";
        return new(AppVersion, listing?.Id ?? "", name, tabs, items.ToArray(), next, Path.Combine(p.DirectoryFor(DownloadMode.Mp4), folder), Path.Combine(p.DirectoryFor(DownloadMode.Mp3), folder), Batch(key), added, skipped);
    }
    DownloadGroup[] ChannelGroups(string key) { lock (gate) return groups.Where(g => g.ChannelKey == key).ToArray(); }
    /// <summary>The channel's unfinished batches and those that ran together with them; when all have finished, the last ones.</summary>
    ChannelBatch? Batch(string key)
    {
        lock (gate)
        {
            var all = groups.Where(g => g.ChannelKey == key).Select(g => (Group: g, Jobs: jobs.Where(j => j.GroupId == g.Id && j.State != JobState.Cancelled).ToArray())).Where(g => g.Jobs.Length > 0).OrderByDescending(g => g.Jobs[0].CreatedAt).ToArray();
            var together = new List<(DownloadGroup Group, DownloadJob[] Jobs)>(); var began = DateTimeOffset.MinValue;
            foreach (var g in all) if (g.Jobs.Any(LibraryActions.InQueue) || g.Jobs.Max(j => j.CompletedAt ?? j.CreatedAt) >= began) { together.Add(g); began = g.Jobs[0].CreatedAt; }
            if (together.Count == 0) return null;
            var js = together.SelectMany(g => g.Jobs).ToArray(); var failed = js.Where(j => j.State == JobState.Failed).ToArray();
            string[] Ids(DownloadMode mode, JobState state) => js.Where(j => j.Mode == mode && j.State == state).Select(j => ChannelPage.VideoId(j.Url) ?? "").Take(ReplyIds).ToArray();
            ChannelEnded Ended(DownloadMode mode) => new(Ids(mode, JobState.Completed), Ids(mode, JobState.Failed));
            return new(js.Length, js.Count(j => j.State == JobState.Completed), failed.Length, js.Count(j => j.State == JobState.Paused), js.Count(j => LibraryActions.InQueue(j) && j.State != JobState.Paused),
                together.Select(g => g.Group.Stopped).FirstOrDefault(s => s is not null), js.FirstOrDefault(j => j.State is JobState.Downloading or JobState.Analyzing or JobState.Processing)?.Title,
                Ended(DownloadMode.Mp4), Ended(DownloadMode.Mp3), failed.TakeLast(10).Select(j => new ChannelFailure(ChannelPage.VideoId(j.Url) ?? "", j.Title, j.Error ?? "")).ToArray());
        }
    }
    (int Added, int Skipped) StartChannel(IntakeRequest request, string key)
    {
        var q = request.Channel!; var listing = FindListing(key) ?? throw new IOException("影片清單已過期，請按「重新讀取」");
        Dictionary<string, ChannelItem> listed; string name;
        lock (listing.Items) { listed = listing.Items.ToDictionary(i => i.Id); name = listing.Name; }
        lock (gate) if (jobs.Any(j => j.RequestId.StartsWith(request.RequestId + ":", StringComparison.Ordinal))) return (0, 0); // the same request again
        var mode = q.Format == "mp3" ? DownloadMode.Mp3 : DownloadMode.Mp4; var p = Settings; p.Validate();
        // A batch runs unattended: nothing in it may open a window or a dialog.
        var options = Json.Decode<Preferences>(Json.Encode(p));
        if (options.DuplicateAction == "ask") options.DuplicateAction = "rename";
        if (options.Mp3MetadataMode == "before") options.Mp3MetadataMode = "after";
        var group = new DownloadGroup { ChannelKey = key, Title = name.Length > 0 ? name : key[(key.LastIndexOf('/') + 1)..], Url = ChannelPage.Base(request.Url), DiscoveryComplete = true };
        var directory = Path.Combine(p.DirectoryFor(mode), Validation.SafeName(group.Title)); var again = (q.Again ?? []).ToHashSet();
        var known = KnownVideos(); var added = new List<DownloadJob>(); var ids = q.Ids!.Distinct().ToArray();
        foreach (var id in ids)
        {
            if (!listed.TryGetValue(id, out var item)) continue;
            var state = known.GetValueOrDefault((id, mode));
            if (state == "queue" || state == "done" && !again.Contains(id)) continue;
            added.Add(new DownloadJob { GroupId = group.Id, RequestId = request.RequestId + ":" + id, Url = ChannelPage.VideoUrl(id), Title = item.Title, Mode = mode, OutputFormat = mode == DownloadMode.Mp3 ? p.AudioFormat : p.VideoFormat, Options = options, Height = p.VideoHeight, AudioKbps = p.AudioKbps, Directory = directory, Duration = item.Duration });
        }
        if (added.Count == 0) return (0, ids.Length);
        store.SaveGroup(group); store.AddMany(added);
        lock (gate) { groups.Add(group); jobs.AddRange(added); }
        Notify?.Invoke($"已加入頻道下載：{group.Title}（{added.Count} 條）");
        return (added.Count, ids.Length - added.Count);
    }

    // Channel videos never use a YouTube account: hundreds of downloads could get it banned.
    bool InChannel(DownloadJob j) { if (j.GroupId is null) return false; lock (gate) return groups.Any(g => g.Id == j.GroupId && g.ChannelKey is not null); }
    /// <summary>The queued videos that may start now. Channel videos go slowly and leave room for other downloads. Call inside the gate.</summary>
    DownloadJob[] NextJobs()
    {
        int free = Settings.Concurrency - running.Count; if (free <= 0) return [];
        var channels = groups.Where(g => g.ChannelKey is not null).Select(g => g.Id).ToHashSet();
        bool Paced(DownloadJob j) => j.GroupId is not null && channels.Contains(j.GroupId);
        var next = new List<DownloadJob>(); DownloadJob? video = null;
        foreach (var j in jobs)
        {
            if (j.State != JobState.Queued) continue;
            if (!Paced(j)) { next.Add(j); if (next.Count == free) return next.ToArray(); }
            else video ??= j;
        }
        if (video is not null && DateTimeOffset.UtcNow - lastChannelStart >= ChannelSpacing && jobs.Count(j => running.ContainsKey(j.Id) && Paced(j)) < ChannelPage.Concurrency) { lastChannelStart = DateTimeOffset.UtcNow; next.Add(video); }
        return next.ToArray();
    }
    /// <summary>After a channel video failed: pauses the rest when they would fail as well. True when this one waits with them.</summary>
    bool StopChannel(DownloadJob job, Exception error)
    {
        DownloadGroup group; string reason; bool throttled = ChannelPage.Throttled((error as DownloadException)?.Stderr);
        lock (gate)
        {
            group = groups.First(g => g.Id == job.GroupId);
            var failures = failuresInARow[group.Id] = failuresInARow.GetValueOrDefault(group.Id) + 1;
            if (!throttled && failures < ChannelPage.FailuresBeforeStop) return false;
            var waiting = jobs.Where(j => j.GroupId == group.Id && j.State == JobState.Queued).ToArray();
            if (!throttled && waiting.Length == 0) return false;
            failuresInARow.Remove(group.Id);
            reason = throttled ? ChannelPage.ThrottledText : $"連續 {ChannelPage.FailuresBeforeStop} 條影片失敗，已暫停。最後一條的原因：{error.Message}";
            foreach (var j in waiting) j.State = JobState.Paused;
            store.SaveMany(waiting); var first = group.Stopped is null; group.Stopped = reason; store.SaveGroup(group);
            if (!first) return throttled;
        }
        if (Settings.NotifyFailure) Notify?.Invoke($"頻道下載已暫停：{group.Title}。{reason}");
        return throttled;
    }
    /// <summary>Pauses every unfinished download of a playlist or channel.</summary>
    public async Task PauseGroup(string groupId)
    {
        var stopping = new List<Task>();
        lock (gate)
        {
            var changed = jobs.Where(j => j.GroupId == groupId && LibraryActions.InQueue(j) && j.State is not (JobState.Paused or JobState.PendingChoice)).ToArray();
            foreach (var j in changed) { j.State = JobState.Paused; j.Speed = 0; j.Eta = 0; if (running.TryGetValue(j.Id, out var r)) { r.ct.Cancel(); stopping.Add(r.task); } }
            store.SaveMany(changed);
        }
        await Task.WhenAll(stopping);
    }
    /// <summary>Continues the paused downloads of a playlist or channel; with <paramref name="failed"/>, queues the failed ones again instead.</summary>
    public void ResumeGroup(string groupId, bool failed)
    {
        lock (gate)
        {
            var wanted = failed ? JobState.Failed : JobState.Paused;
            var changed = jobs.Where(j => j.GroupId == groupId && !j.IsGroupRoot && j.State == wanted && !(running.TryGetValue(j.Id, out var r) && !r.task.IsCompleted)).ToArray();
            if (changed.Length == 0) return;
            foreach (var j in changed) { j.State = JobState.Queued; j.Error = null; j.Retry = 0; }
            store.SaveMany(changed); failuresInARow.Remove(groupId);
            var g = groups.First(x => x.Id == groupId); g.Stopped = null; g.Notified = false; store.SaveGroup(g);
        }
    }
}
