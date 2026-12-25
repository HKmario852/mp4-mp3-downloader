using System.Text.RegularExpressions;
namespace Omni.Core;

/// <summary>What the extension's channel panel asks for. Sent as an <see cref="IntakeRequest"/> whose mode is "channel",
/// so an older Omni rejects it instead of downloading the channel page as one video.</summary>
/// <param name="Action">list, start, pause, resume or retry.</param>
/// <param name="Listing">The listing [From] counts in; another listing starts again at 0.</param>
/// <param name="From">First video wanted; -1 asks for the progress only.</param>
/// <param name="Again">Videos the user ticked although they are already downloaded.</param>
public sealed record ChannelQuery(string Action, string? Listing = null, int From = 0, bool Refresh = false, string? Format = null, string[]? Ids = null, string[]? Again = null);
public sealed record ChannelTab(string Tab, int Count, bool Done, string? Error);
/// <param name="Block">Why "select all" leaves it out: live, upcoming or members.</param>
/// <param name="Mp4">done, queue, failed or null; the same for [Mp3].</param>
public sealed record ChannelItem(string Id, string Title, string Tab, double? Duration, string? Block, string? Mp4, string? Mp3);
public sealed record ChannelFailure(string Id, string Title, string Error);
/// <summary>Ids of the videos that finished, per format.</summary>
public sealed record ChannelEnded(string[] Done, string[] Failed);
public sealed record ChannelBatch(int Total, int Done, int Failed, int Paused, int Active, string? Stopped, string? Current, ChannelEnded Mp4, ChannelEnded Mp3, ChannelFailure[] Failures);
public sealed record ChannelReply(string AppVersion, string Listing, string Name, ChannelTab[] Tabs, ChannelItem[] Items, int Next, string Mp4Directory, string Mp3Directory, ChannelBatch? Batch, int Added = 0, int Skipped = 0);

public static partial class ChannelPage
{
    public static readonly string[] Tabs = ["videos", "shorts", "streams"];
    public const int MaxStart = 10000;
    /// <summary>Two videos at a time, a new one at most every 15 seconds: about 240 an hour, under YouTube's limit of
    /// about 300 an hour for visitors who are not signed in (yt-dlp wiki, Extractors › YouTube).</summary>
    public const int Concurrency = 2;
    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(15);
    /// <summary>A batch stops after this many failures in a row, for example when the connection is down.</summary>
    public const int FailuresBeforeStop = 5;

    [GeneratedRegex(@"^/(@[^/]{1,200}|channel/UC[A-Za-z0-9_-]{22}|c/[^/]{1,200}|user/[^/]{1,200})(?:/|$)")] private static partial Regex ChannelPath();
    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")] private static partial Regex VideoIdPattern();
    [GeneratedRegex(@"not a bot|HTTP Error 429|Too Many Requests|rate.limited by YouTube|content isn.t available, try again later", RegexOptions.IgnoreCase)] private static partial Regex ThrottlePattern();
    [GeneratedRegex(@"does not have an? \w+ tab", RegexOptions.IgnoreCase)] private static partial Regex NoTabPattern();

    /// <summary>The channel's address without its tab, such as https://www.youtube.com/@name; throws for any other page.</summary>
    public static string Base(string url)
    {
        var u = Validation.WebUrl(url, true);
        var match = ChannelPath().Match(u.AbsolutePath);
        if (!match.Success || u.Host == "youtu.be") throw new ArgumentException("這不是 YouTube 頻道頁面");
        return "https://www.youtube.com/" + match.Groups[1].Value;
    }
    /// <summary>Handles ignore upper and lower case; channel ids do not.</summary>
    public static string Key(string url) { var b = Base(url); return b.Contains("/channel/", StringComparison.Ordinal) ? b : b.ToLowerInvariant(); }
    public static bool IsVideoId(string id) => VideoIdPattern().IsMatch(id);
    /// <summary>The video a YouTube address points to, or null.</summary>
    public static string? VideoId(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Host is not ("youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtu.be")) return null;
        var path = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries); string? id = null;
        if (u.Host == "youtu.be") id = path.FirstOrDefault();
        else if (path is ["watch"]) { try { id = Validation.Query(u).GetValueOrDefault("v"); } catch (ArgumentException) { } }
        else if (path is ["shorts" or "live" or "embed", var last, ..]) id = last;
        return id is not null && IsVideoId(id) ? id : null;
    }
    public static string VideoUrl(string id) => "https://www.youtube.com/watch?v=" + id;
    /// <summary>YouTube is refusing this connection, not this video, so the rest of the batch would fail too.</summary>
    public static bool Throttled(string? stderr) => stderr is not null && ThrottlePattern().IsMatch(stderr);
    public static bool HasNoTab(string stderr) => NoTabPattern().IsMatch(stderr);
    public const string ThrottledText = "YouTube 暫時限制了這條網絡連線（要求登入或流量過多）。已停止，請過一兩小時再繼續；Omni 不會繞過驗證。";

    public static void Validate(IntakeRequest r)
    {
        var q = r.Channel ?? throw new ArgumentException("無效請求");
        Base(r.Url);
        if (r.Cookies is not null || r.OutputFormat is not null || q.Action is not ("list" or "start" or "pause" or "resume" or "retry") || q.From < -1) throw new ArgumentException("無效請求");
        if (q.Action != "start") return;
        if (q.Format is not ("mp3" or "mp4") || q.Ids is not { Length: > 0 }) throw new ArgumentException("請先選擇影片及格式");
        if (q.Ids.Length > MaxStart) throw new ArgumentException($"一次最多加入 {MaxStart} 條影片，請分批下載");
        if (q.Ids.Concat(q.Again ?? []).Any(id => !IsVideoId(id))) throw new ArgumentException("無效影片編號");
    }
}
