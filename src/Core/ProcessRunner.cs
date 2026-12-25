using System.Diagnostics;
using System.Text;
namespace Omni.Core;
public static class ProcessRunner
{
    public static async Task<string> Run(string executable, IEnumerable<string> args, Action<string>? line, CancellationToken ct)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var p = new Process { StartInfo = start };
        var output = new StringBuilder(); var error = new StringBuilder();
        if (!p.Start()) throw new IOException("無法啟動下載工具");
        using var reg = ct.Register(() => { try { if (!p.HasExited) p.Kill(true); } catch (InvalidOperationException) { } });
        var stdout = Task.Run(async () => { while (await p.StandardOutput.ReadLineAsync() is { } s) { if (output.Length < 16_000_000) output.AppendLine(s); line?.Invoke(s); } });
        var stderr = Task.Run(async () => { while (await p.StandardError.ReadLineAsync() is { } s) { if (error.Length < 32_000) error.AppendLine(s); } });
        await p.WaitForExitAsync(CancellationToken.None); await Task.WhenAll(stdout, stderr); ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0) throw new DownloadException(Diagnose(error.ToString()), Redact(error.ToString()));
        return output.ToString();
    }
    public static string Redact(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"https?://\S+|(?i)(cookie|authorization|token)\s*[:=].*", "[已隱藏敏感資料]");
    public static string Diagnose(string s) => s.Contains("Requested format is not available", StringComparison.OrdinalIgnoreCase) ? "來源沒有所選格式的原生音訊，請改選 MP3／FLAC；未進行有損降級。" : s.Contains("Cloudflare", StringComparison.OrdinalIgnoreCase) ? "網站的防機械人驗證阻擋下載，請改用可直接存取的來源；本工具不會繞過驗證。" : s.Contains("members-only", StringComparison.OrdinalIgnoreCase) || s.Contains("available to this channel's members", StringComparison.OrdinalIgnoreCase) || s.Contains("Join this channel", StringComparison.OrdinalIgnoreCase) ? "會員限定影片。請用已加入會員的帳號在瀏覽器開啟這條影片，再用該頁的 Omni 按鈕單獨下載。" : s.Contains("confirm your age", StringComparison.OrdinalIgnoreCase) ? "影片需要 YouTube 登入及年齡確認。請先用自己的帳號在瀏覽器完成確認，再於設定 → 網絡匯入該帳號的 Cookie 檔案，或用已登入瀏覽器的擴充功能重新傳送。" : s.Contains("requires authentication", StringComparison.OrdinalIgnoreCase) || s.Contains("--cookies", StringComparison.Ordinal) || s.Contains("NSFW", StringComparison.OrdinalIgnoreCase) || s.Contains("age-restricted", StringComparison.OrdinalIgnoreCase) ? "內容需要登入才能觀看（例如 X 的敏感或年齡限制帖文）。請用自己的帳號在瀏覽器登入該網站，匯出 Netscape cookies.txt，再於設定 → 網絡匯入。" : s.Contains("Sign in", StringComparison.OrdinalIgnoreCase) || s.Contains("403") ? "網站要求登入或拒絕存取，請重新登入並從擴充功能重送；會員權限仍由網站決定。" : s.Contains("No space", StringComparison.OrdinalIgnoreCase) ? "儲存空間不足，請釋放空間後重試。" : s.Contains("ffmpeg", StringComparison.OrdinalIgnoreCase) ? "媒體處理失敗，請檢查 ffmpeg 與來源格式。" : "下載失敗，請檢查網路或更新 yt-dlp，詳細原因見原始診斷。";
}
public sealed class DownloadException(string message, string stderr) : Exception(message) { public string Stderr { get; } = stderr; }
