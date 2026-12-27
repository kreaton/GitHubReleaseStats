using System.Globalization;

namespace GitHubReleaseStats.Tests;

public class ModelTests
{
    public ModelTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    internal static ReleaseStats Release(string tag, int day, bool prerelease = false, bool draft = false, params (string Name, long Downloads)[] assets) => new()
    {
        Id = day, Tag = tag, PublishedAt = new DateTime(2026, 1, day), IsPrerelease = prerelease, IsDraft = draft,
        Assets = assets.Select(a => new AssetStats { Name = a.Name, Downloads = a.Downloads, Size = 10 }).ToList(),
    };

    [Theory]
    [InlineData("RELEASES", true)]
    [InlineData("RELEASES-win", true)]
    [InlineData("releases.win.json", true)]
    [InlineData("assets.win.json", true)]
    [InlineData("App-1.0.0-full.nupkg", true)]
    [InlineData("latest-mac.yml", true)]
    [InlineData("Setup.exe.blockmap", true)]
    [InlineData("SHA256SUMS.txt", true)]
    [InlineData("app_checksums.txt", true)]
    [InlineData("App-win-Setup.exe", false)]
    [InlineData("App-win-Portable.zip", false)]
    [InlineData("data.json", false)]
    [InlineData("latest-news.txt", false)]
    public void Files_for_auto_updates_are_told_from_installers(string name, bool update) =>
        Assert.Equal(update, new AssetStats { Name = name }.IsUpdateFile);

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1 MB")]
    [InlineData(5L * 1024 * 1024 * 1024 * 1024 * 1024, "5120 TB")]
    public void Sizes_are_readable(long bytes, string text) => Assert.Equal(text, AssetStats.FormatSize(bytes));

    [Fact]
    public void Counting_installers_only_leaves_out_update_files_and_rescales_the_bars()
    {
        var repo = new RepoStats
        {
            Name = "r", FullName = "o/r",
            AllReleases = [Release("v2", 2, assets: [("Setup.exe", 5), ("RELEASES", 100)]), Release("v1", 1, assets: ("Setup.exe", 10))],
        };
        repo.ApplyPrereleaseFilter(true);
        Assert.Equal(115, repo.Downloads);

        repo.SetInstallersOnly(true);
        Assert.Equal(15, repo.Downloads);
        Assert.Equal([0.5, 1], repo.Releases.Select(r => r.BarFraction));
        Assert.Equal(105, repo.Releases[0].AllDownloads);
    }

    [Fact]
    public void The_latest_release_is_a_finished_one_if_there_is_any()
    {
        var repo = new RepoStats
        {
            Name = "r", FullName = "o/r",
            AllReleases = [Release("draft", 4, draft: true), Release("beta", 3, prerelease: true), Release("v1", 1), Release("v2", 2)],
        };
        repo.ApplyPrereleaseFilter(true);
        Assert.Equal("v2", repo.LatestTag);

        repo.AllReleases.RemoveAll(r => r.Kind == "Release");
        repo.ApplyPrereleaseFilter(true);
        Assert.Equal("draft", repo.LatestTag);

        repo.ApplyPrereleaseFilter(false);
        Assert.Equal(["draft"], repo.Releases.Select(r => r.Tag));
    }

    [Fact]
    public void Names_and_flags_are_only_shown_when_they_say_something()
    {
        Assert.Equal("v1", new ReleaseStats { Tag = "v1", Name = "v1" }.DisplayName);
        Assert.Equal("v1 — First", new ReleaseStats { Tag = "v1", Name = "First" }.DisplayName);
        Assert.Equal("private archived error", new RepoStats { Name = "r", FullName = "o/r", IsPrivate = true, IsArchived = true, Error = "x" }.Flags);
    }
}
