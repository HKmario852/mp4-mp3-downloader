using Omni.Core;
using Xunit;
namespace Omni.Tests;
public sealed class CookieSiteTests : IDisposable
{
    readonly string file = Path.GetTempFileName();
    public void Dispose() => File.Delete(file);
    string Jar(params string[] domains)
    {
        File.WriteAllLines(file, new[] { "# Netscape HTTP Cookie File" }.Concat(domains.Select(d => $"{d}\tTRUE\t/\tTRUE\t0\tauth_token\tx")));
        return file;
    }

    [Theory]
    [InlineData("https://x.com/user/status/1", true)]
    [InlineData("https://twitter.com/user/status/1", true)]
    [InlineData("https://mobile.twitter.com/user/status/1", true)]
    [InlineData("https://www.youtube.com/watch?v=a", false)]
    public void UsesXCookiesOnlyForX(string url, bool expected) => Assert.Equal(expected, Validation.CookieFileCovers(Jar(".x.com"), url));

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=a", true)]
    [InlineData("https://youtu.be/a", true)]
    [InlineData("https://music.youtube.com/watch?v=a", true)]
    [InlineData("https://x.com/user/status/1", false)]
    public void UsesYouTubeCookiesOnlyForYouTube(string url, bool expected) => Assert.Equal(expected, Validation.CookieFileCovers(Jar(".youtube.com"), url));

    [Fact]
    public void ReadsHttpOnlyLinesAndIgnoresComments()
    {
        File.WriteAllLines(file, ["# Netscape HTTP Cookie File", "# .x.com\tTRUE\t/\tTRUE\t0\tc\tv", "#HttpOnly_.twitter.com\tTRUE\t/\tTRUE\t0\tauth_token\tv"]);
        Assert.True(Validation.CookieFileCovers(file, "https://x.com/a/status/1"));
        File.WriteAllLines(file, ["# Netscape HTTP Cookie File", "# .x.com\tTRUE\t/\tTRUE\t0\tc\tv"]);
        Assert.False(Validation.CookieFileCovers(file, "https://x.com/a/status/1"));
    }

    [Fact]
    public void ExplainsSignInForSensitivePosts()
    {
        Assert.Contains("cookies.txt", ProcessRunner.Diagnose("ERROR: [twitter] 123: NSFW tweet requires authentication. Use --cookies-from-browser or --cookies for the authentication."));
        Assert.Contains("cookies.txt", ProcessRunner.Diagnose("ERROR: [twitter] 9: You are not authorized to view this protected tweet. Use --cookies-from-browser or --cookies for the authentication."));
        Assert.Contains("年齡確認", ProcessRunner.Diagnose("ERROR: Sign in to confirm your age. Use --cookies-from-browser or --cookies")); // YouTube keeps its own message
    }

    [Fact]
    public async Task KeepsItsOwnCopySoTheOriginalCanBeDeleted()
    {
        var root = Directory.CreateTempSubdirectory("omni-cookie-test-").FullName;
        try
        {
            var store = new Store(Path.Combine(root, "data"));
            await using var engine = new Downloader(store, root, Path.Combine(root, "work"));
            var original = Path.Combine(root, "youtube-cookies.txt"); File.Copy(Jar(".youtube.com"), original);
            engine.SaveSettings(new Preferences { CookieFile = original });
            Assert.Equal(engine.ImportedCookieCopy, engine.Settings.CookieFile);
            Assert.Equal(engine.ImportedCookieCopy, store.Preferences().CookieFile);
            File.Delete(original);
            Assert.True(Validation.CookieFileCovers(engine.Settings.CookieFile, "https://www.youtube.com/watch?v=a"));
            engine.SaveSettings(engine.Settings); // saving again keeps the copy
            Assert.True(File.Exists(engine.ImportedCookieCopy));
            engine.SaveSettings(new Preferences { CookieFile = "" }); // turning it off removes the copy
            Assert.False(File.Exists(engine.ImportedCookieCopy));
            var invalid = Path.Combine(root, "notes.txt"); File.WriteAllText(invalid, "hello");
            Assert.Throws<IOException>(() => engine.SaveSettings(new Preferences { CookieFile = invalid }));
            engine.SaveSettings(new Preferences { CookieFile = Path.Combine(root, "gone.txt") }); // a missing file is kept as is, not an error
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }
}
