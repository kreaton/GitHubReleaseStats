using static GitHubReleaseStats.Tests.ModelTests;

namespace GitHubReleaseStats.Tests;

/// <summary>Runs the main view model on a cached fetch, so without the network or the user's own settings.</summary>
public sealed class MainViewModelTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly string _settings = MainViewModel.SettingsPath, _cache = ReleaseCache.Folder;

    public MainViewModelTests()
    {
        MainViewModel.SettingsPath = _temp.File("settings.json");
        ReleaseCache.Folder = _temp.File("cache");
        ReleaseCache.Save(new CachedFetch
        {
            Account = "Octo",
            FetchedAt = new DateTime(2026, 1, 1),
            Repos =
            [
                new() { Name = "small", FullName = "octo/small", Description = "A clock", AllReleases = [Release("v1", 1, assets: ("Setup.exe", 5))] },
                new() { Name = "big", FullName = "octo/big", AllReleases =
                    [Release("v2-beta", 2, prerelease: true, assets: ("Setup.exe", 1)), Release("v1", 1, assets: [("Setup, x64.exe", 20), ("RELEASES", 300)])] },
                new() { Name = "secret", FullName = "octo/secret", IsPrivate = true, AllReleases = [Release("v1", 1, assets: ("Setup.exe", 2))] },
                new() { Name = "fork", FullName = "octo/fork", IsFork = true, AllReleases = [Release("v1", 1)] },
                new() { Name = "empty", FullName = "octo/empty" },
            ],
        });
    }

    public void Dispose()
    {
        MainViewModel.SettingsPath = _settings;
        ReleaseCache.Folder = _cache;
        _temp.Dispose();
    }

    private static MainViewModel Load()
    {
        var model = new MainViewModel { Account = " octo " };
        Assert.True(model.TryLoadCache());
        return model;
    }

    private static string[] Shown(MainViewModel model) => model.ReposView.Cast<RepoStats>().Select(r => r.Name).ToArray();

    [Fact]
    public void Cached_repositories_are_shown_with_the_most_downloaded_first()
    {
        var model = Load();
        Assert.Equal(["big", "small", "secret"], Shown(model));
        Assert.Equal((3, 4, 328L, "big"), (model.RepoCount, model.ReleaseCount, model.TotalDownloads, model.TopRepo));
        Assert.Equal("big", model.SelectedRepo!.Name);
        Assert.Contains("cached data", model.Status);
    }

    [Fact]
    public void An_unknown_account_or_damaged_cache_is_not_loaded()
    {
        Assert.False(new MainViewModel { Account = "nobody" }.TryLoadCache());
        Assert.False(new MainViewModel { Account = "" }.TryLoadCache());
        File.WriteAllText(_temp.File(@"cache\octo.json"), "{ not json");
        Assert.False(new MainViewModel { Account = "octo" }.TryLoadCache());
    }

    [Fact]
    public void Filters_decide_what_is_listed_and_counted()
    {
        var model = Load();
        model.IncludePrivate = false;
        Assert.Equal(["big", "small"], Shown(model));
        model.FilterText = "CLOCK";
        Assert.Equal(["small"], Shown(model));
        Assert.Equal(5, model.TotalDownloads);
        model.FilterText = "";
        model.IncludeForks = true;
        model.HideWithoutReleases = false;
        Assert.Equal(["big", "empty", "fork", "small"], Shown(model).Order());
    }

    [Fact]
    public void Counting_options_change_the_totals_and_are_remembered()
    {
        var model = Load();
        model.InstallersOnly = true;
        Assert.Equal(28, model.TotalDownloads);
        model.IncludePrereleases = false;
        Assert.Equal(27, model.TotalDownloads);

        var next = new MainViewModel();
        Assert.True(next.InstallersOnly);
        Assert.False(next.IncludePrereleases);
        Assert.Equal("octo", next.Account);
    }

    [Fact]
    public void The_token_is_never_saved()
    {
        var model = Load();
        model.Token = "ghp_secret";
        model.InstallersOnly = true;
        Assert.DoesNotContain("ghp_secret", File.ReadAllText(MainViewModel.SettingsPath));
    }

    [Fact]
    public void The_export_quotes_commas_and_follows_the_filters()
    {
        var model = Load();
        model.FilterText = "big";
        model.InstallersOnly = true;
        var file = _temp.File("out.csv");
        model.ExportCsv(file);
        Assert.Equal(
        [
            "repository,tag,release_name,published,release_type,asset,asset_kind,size_bytes,downloads",
            "octo/big,v2-beta,,2026-01-02 00:00,Pre-release,Setup.exe,Installer,10,1",
            "octo/big,v1,,2026-01-01 00:00,Release,\"Setup, x64.exe\",Installer,10,20",
        ], File.ReadAllLines(file));
    }

    [Fact]
    public void The_delete_command_names_the_right_release()
    {
        var model = Load();
        var release = model.AllRepos.Single(r => r.Name == "small").AllReleases[0];
        Assert.Equal("gh release delete \"v1\" --repo octo/small --yes", model.GhDeleteCommand(release, deleteTag: false));
        Assert.EndsWith(" --cleanup-tag", model.GhDeleteCommand(release, deleteTag: true));
        Assert.Equal("gh api -X DELETE repos/OWNER/REPO/releases/9", model.GhDeleteCommand(new ReleaseStats { Id = 9, Tag = "(untagged)" }, true));
    }

    [Fact]
    public async Task Nothing_is_deleted_without_a_token_or_when_the_user_cancels()
    {
        var model = Load();
        var release = model.SelectedRelease!;
        string? error = null;
        model.ShowError = (title, _) => error = title;
        model.ConfirmDelete = (_, _) => throw new InvalidOperationException("must not ask");
        await model.DeleteReleaseAsync(release);
        Assert.Equal("No token", error);

        model.Token = "t";
        model.ConfirmDelete = (_, _) => null;
        await model.DeleteReleaseAsync(release);
        Assert.Contains(release, model.SelectedRepo!.AllReleases);
    }
}
