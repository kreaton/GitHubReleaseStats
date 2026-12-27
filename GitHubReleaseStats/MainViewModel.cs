using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Input;

namespace GitHubReleaseStats;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public sealed class RelayCommand(Func<object?, Task> execute, Func<bool>? canExecute = null) : ICommand
{
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => { execute(); return Task.CompletedTask; }, canExecute) { }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public async void Execute(object? parameter) => await execute(parameter);
}

public sealed class MainViewModel : ObservableObject
{
    internal static string SettingsPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GitHubReleaseStats", "settings.json");

    private readonly ObservableCollection<RepoStats> _repos = [];
    private CancellationTokenSource? _cts;

    public MainViewModel()
    {
        ReposView = CollectionViewSource.GetDefaultView(_repos);
        ReposView.Filter = FilterRepo;
        ReposView.SortDescriptions.Add(new SortDescription(nameof(RepoStats.Downloads), ListSortDirection.Descending));

        FetchCommand = new RelayCommand(_ => LoadOrFetchAsync(), () => !IsBusy && !string.IsNullOrWhiteSpace(Account));
        RefreshCommand = new RelayCommand(_ => FetchAsync(), () => !IsBusy && !string.IsNullOrWhiteSpace(Account));
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        DetectTokenCommand = new RelayCommand(DetectToken, () => !IsBusy);
        ExportCommand = new RelayCommand(() =>
        {
            if (RequestExportPath?.Invoke() is { } path) ExportCsv(path);
        }, () => !IsBusy && _repos.Any(r => r.ReleaseCount > 0));

        LoadSettings();
    }

    public ICollectionView ReposView { get; }
    public IEnumerable<RepoStats> AllRepos => _repos;
    /// <summary>Shows the cached result for the account if there is one, and only calls GitHub when there is not.</summary>
    public ICommand FetchCommand { get; }
    /// <summary>Always calls GitHub and replaces the cache.</summary>
    public ICommand RefreshCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand DetectTokenCommand { get; }
    public ICommand ExportCommand { get; }

    /// <summary>Raised when the token is discovered so the view can update its PasswordBox.</summary>
    public event Action<string>? TokenDiscovered;

    /// <summary>Set by the view: confirms deleting a release. Returns null to cancel, otherwise whether to keep the git tag.</summary>
    public Func<RepoStats, ReleaseStats, bool?>? ConfirmDelete { get; set; }

    /// <summary>Set by the view: shows an error in a message box (title, message).</summary>
    public Action<string, string>? ShowError { get; set; }

    /// <summary>Set by the view: shows a save dialog and returns the chosen path (or null).</summary>
    public Func<string?>? RequestExportPath { get; set; }

    private string _account = "";
    public string Account { get => _account; set => Set(ref _account, value); }

    public string Token { get; set; } = "";

    private bool _includeForks;
    public bool IncludeForks { get => _includeForks; set { if (Set(ref _includeForks, value)) RefreshView(); } }

    private bool _includePrivate = true;
    /// <summary>Private repos only appear when the token belongs to the account; this hides them from the list and totals.</summary>
    public bool IncludePrivate { get => _includePrivate; set { if (Set(ref _includePrivate, value)) { RefreshView(); SaveSettings(); } } }

    private bool _hideWithoutReleases = true;
    public bool HideWithoutReleases { get => _hideWithoutReleases; set { if (Set(ref _hideWithoutReleases, value)) RefreshView(); } }

    private bool _includePrereleases = true;
    public bool IncludePrereleases
    {
        get => _includePrereleases;
        set
        {
            if (!Set(ref _includePrereleases, value)) return;
            foreach (var r in _repos) r.ApplyPrereleaseFilter(value);
            ApplyCountMode();
            SaveSettings();
        }
    }

    private bool _installersOnly;
    /// <summary>Leave auto-update and metadata files (RELEASES, releases.*.json, .nupkg, latest.yml, checksums…) out of all totals.</summary>
    public bool InstallersOnly
    {
        get => _installersOnly;
        set { if (Set(ref _installersOnly, value)) { ApplyCountMode(); SaveSettings(); } }
    }

    private void ApplyCountMode()
    {
        foreach (var r in _repos) r.SetInstallersOnly(InstallersOnly);
        long top = _repos.Count == 0 ? 0 : _repos.Max(r => r.Downloads);
        foreach (var r in _repos) r.BarFraction = top == 0 ? 0 : (double)r.Downloads / top;
        var (repo, release) = (SelectedRepo, SelectedRelease);
        RefreshView(); // re-sorts by the new download counts and updates the summary cards
        if (repo is not null) { SelectedRepo = repo; SelectedRelease = release; } // keep selection across the re-sort
    }

    private string _filterText = "";
    public string FilterText { get => _filterText; set { if (Set(ref _filterText, value)) RefreshView(); } }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set { Set(ref _isBusy, value); CommandManager.InvalidateRequerySuggested(); } }

    private string _status = "Enter a GitHub user or organization and press Fetch.";
    public string Status { get => _status; private set => Set(ref _status, value); }

    private string _rateLimitText = "";
    public string RateLimitText { get => _rateLimitText; private set => Set(ref _rateLimitText, value); }

    private double _progress;
    public double Progress { get => _progress; private set => Set(ref _progress, value); }

    private RepoStats? _selectedRepo;
    public RepoStats? SelectedRepo
    {
        get => _selectedRepo;
        set { if (Set(ref _selectedRepo, value)) SelectedRelease = value?.Releases.FirstOrDefault(); }
    }

    private ReleaseStats? _selectedRelease;
    public ReleaseStats? SelectedRelease { get => _selectedRelease; set => Set(ref _selectedRelease, value); }

    // Summary over the visible repos
    public int RepoCount => VisibleRepos.Count();
    public int ReleaseCount => VisibleRepos.Sum(r => r.ReleaseCount);
    public int AssetCount => VisibleRepos.Sum(r => r.AssetCount);
    public long TotalDownloads => VisibleRepos.Sum(r => r.Downloads);
    public string TopRepo => VisibleRepos.OrderByDescending(r => r.Downloads).FirstOrDefault() is { Downloads: > 0 } top
        ? top.Name : "—";

    private IEnumerable<RepoStats> VisibleRepos => ReposView.Cast<RepoStats>();

    private bool FilterRepo(object o)
    {
        var r = (RepoStats)o;
        if (!IncludeForks && r.IsFork) return false;
        if (!IncludePrivate && r.IsPrivate) return false;
        if (HideWithoutReleases && r.ReleaseCount == 0 && r.Error is null) return false;
        if (FilterText.Length > 0 &&
            !r.Name.Contains(FilterText, StringComparison.OrdinalIgnoreCase) &&
            !(r.Description?.Contains(FilterText, StringComparison.OrdinalIgnoreCase) ?? false))
            return false;
        return true;
    }

    private void RefreshView()
    {
        ReposView.Refresh();
        OnPropertyChanged(nameof(RepoCount));
        OnPropertyChanged(nameof(ReleaseCount));
        OnPropertyChanged(nameof(AssetCount));
        OnPropertyChanged(nameof(TotalDownloads));
        OnPropertyChanged(nameof(TopRepo));
    }

    private void DetectToken()
    {
        var token = GitHubClient.DiscoverToken();
        if (token is null)
        {
            Status = "No token found in GITHUB_TOKEN / GH_TOKEN or via `gh auth token`.";
            return;
        }
        Token = token;
        TokenDiscovered?.Invoke(token);
        Status = "Token loaded from environment / GitHub CLI.";
    }

    private CachedFetch? _cache;

    private Task LoadOrFetchAsync()
    {
        if (TryLoadCache()) return Task.CompletedTask;
        return FetchAsync();
    }

    /// <summary>Shows the cached fetch for the current account, if any. Makes no API calls.</summary>
    public bool TryLoadCache()
    {
        var account = Account.Trim();
        if (account.Length == 0 || ReleaseCache.Load(account) is not { } cache) return false;
        SaveSettings();

        _cache = cache;
        _repos.Clear();
        SelectedRepo = null;
        foreach (var r in cache.Repos)
        {
            r.ApplyPrereleaseFilter(IncludePrereleases);
            _repos.Add(r);
        }
        ApplyCountMode();
        SelectedRepo = VisibleRepos.FirstOrDefault();
        Status = $"Showing cached data for {cache.Account} from {cache.FetchedAt:g}, {_repos.Count(r => r.ReleaseCount > 0)} repositories with releases." +
                 (IncludeForks && !cache.ForksIncluded ? " Forks were not queried for releases then." : "") +
                 " Press Refresh to query GitHub again.";
        return true;
    }

    /// <summary>The repository a release belongs to.</summary>
    public RepoStats? RepoOf(ReleaseStats release) => _repos.FirstOrDefault(r => r.AllReleases.Contains(release));

    /// <summary>A gh command that deletes the release; falls back to the REST call for untagged drafts.</summary>
    public string GhDeleteCommand(ReleaseStats release, bool deleteTag)
    {
        var repo = RepoOf(release)?.FullName ?? "OWNER/REPO";
        return release.Tag == "(untagged)"
            ? $"gh api -X DELETE repos/{repo}/releases/{release.Id}"
            : $"gh release delete \"{release.Tag}\" --repo {repo} --yes" + (deleteTag ? " --cleanup-tag" : "");
    }

    /// <summary>
    /// Deletes the release through the GitHub REST API (not the gh CLI), and its git tag unless the user keeps it,
    /// then drops it here and from the cache. Problems are shown in a message box.
    /// </summary>
    public async Task DeleteReleaseAsync(ReleaseStats release)
    {
        if (RepoOf(release) is not { } repo) return;
        if (string.IsNullOrWhiteSpace(Token))
        {
            ShowError?.Invoke("No token",
                "Deleting a release needs a GitHub token with write access to the repository.\n\n" +
                "Press \"Use gh / env token\", or paste a token into the Token box, and try again.");
            return;
        }
        if (ConfirmDelete?.Invoke(repo, release) is not { } keepTag) return;

        IsBusy = true;
        try
        {
            using var client = new GitHubClient(Token);
            await client.DeleteReleaseAsync(repo.FullName, release.Id, CancellationToken.None);

            string tagNote = $" The tag {release.Tag} was kept.";
            string? tagError = null;
            if (!keepTag && release.Tag != "(untagged)")
            {
                try
                {
                    tagNote = await client.DeleteTagAsync(repo.FullName, release.Tag, CancellationToken.None)
                        ? $" The tag {release.Tag} was deleted too."
                        : $" There was no tag {release.Tag} to delete.";
                }
                catch (Exception ex)
                {
                    tagNote = $" The tag {release.Tag} could not be deleted.";
                    tagError = ex.Message;
                }
            }

            repo.AllReleases.Remove(release);
            repo.ApplyPrereleaseFilter(IncludePrereleases);
            if (_cache is not null) ReleaseCache.Save(_cache);
            ApplyCountMode();
            SelectedRepo = repo;
            SelectedRelease = repo.Releases.FirstOrDefault();
            Status = $"Deleted release {release.Tag} from {repo.FullName}." + tagNote;
            if (tagError is not null)
                ShowError?.Invoke("Tag not deleted",
                    $"The release {release.Tag} was deleted, but its git tag could not be:\n\n{tagError}");
        }
        catch (Exception ex)
        {
            Status = "Delete failed.";
            ShowError?.Invoke("Delete failed", $"The release {release.Tag} in {repo.FullName} was not deleted:\n\n{ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task FetchAsync()
    {
        var account = Account.Trim();
        SaveSettings();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsBusy = true;
        Progress = 0;
        _repos.Clear();
        SelectedRepo = null;
        RefreshView();

        using var client = new GitHubClient(Token);
        client.RateLimitChanged += rl => App.Current.Dispatcher.BeginInvoke(() =>
            RateLimitText = $"API: {rl.Remaining:N0}/{rl.Limit:N0} left · resets {rl.Reset.LocalDateTime:t}" +
                            (client.IsAuthenticated ? "" : " · unauthenticated"));
        try
        {
            Status = $"Listing repositories for {account}…";
            var repos = await client.GetReposAsync(account, ct);
            var targets = repos.Where(r => IncludeForks || !r.IsFork).ToList();
            foreach (var r in repos) _repos.Add(r);

            int done = 0;
            using var gate = new SemaphoreSlim(6);
            var tasks = targets.Select(async repo =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    repo.AllReleases = await client.GetReleasesAsync(repo.FullName, ct);
                    repo.ApplyPrereleaseFilter(IncludePrereleases);
                    repo.SetInstallersOnly(InstallersOnly);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { repo.Error = ex.Message; }
                finally
                {
                    gate.Release();
                    var n = Interlocked.Increment(ref done);
                    Progress = 100.0 * n / targets.Count;
                    Status = $"Fetched releases for {n}/{targets.Count} repositories…";
                }
            });
            await Task.WhenAll(tasks);

            _cache = new CachedFetch
            {
                Account = account,
                FetchedAt = DateTime.Now,
                Authenticated = client.IsAuthenticated,
                ForksIncluded = IncludeForks,
                Repos = [.. _repos],
            };
            ReleaseCache.Save(_cache);

            ApplyCountMode();
            var errors = _repos.Count(r => r.Error is not null);
            Status = $"Done. {repos.Count} repositories, {_repos.Count(r => r.ReleaseCount > 0)} with releases" +
                     (errors > 0 ? $", {errors} failed (see Flags column)." : ".") +
                     $" Fetched {DateTime.Now:t}.";
            SelectedRepo = VisibleRepos.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
            RefreshView();
            Status = "Cancelled.";
        }
        catch (Exception ex)
        {
            RefreshView();
            Status = "Error: " + ex.Message;
        }
        finally
        {
            Progress = 0;
            IsBusy = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    public void ExportCsv(string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine("repository,tag,release_name,published,release_type,asset,asset_kind,size_bytes,downloads");
        foreach (var repo in VisibleRepos)
            foreach (var rel in repo.Releases)
            {
                if (rel.Assets.Count == 0)
                    sb.AppendLine(Csv(repo.FullName, rel.Tag, rel.Name, Date(rel.PublishedAt), rel.Kind, "", "", "", "0"));
                foreach (var a in rel.Assets.Where(a => !InstallersOnly || !a.IsUpdateFile))
                    sb.AppendLine(Csv(repo.FullName, rel.Tag, rel.Name, Date(rel.PublishedAt), rel.Kind, a.Name, a.Kind,
                        a.Size.ToString(CultureInfo.InvariantCulture), a.Downloads.ToString(CultureInfo.InvariantCulture)));
            }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        Status = $"Exported to {path}";

        static string Date(DateTime? d) => d?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";
        static string Csv(params string?[] fields) => string.Join(",", fields.Select(f =>
        {
            f ??= "";
            return f.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + f.Replace("\"", "\"\"") + "\"" : f;
        }));
    }

    private sealed record Settings(string Account, bool IncludeForks, bool HideWithoutReleases, bool IncludePrereleases,
        bool InstallersOnly = false, bool IncludePrivate = true);

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath));
            if (s is null) return;
            _account = s.Account;
            _includeForks = s.IncludeForks;
            _hideWithoutReleases = s.HideWithoutReleases;
            _includePrereleases = s.IncludePrereleases;
            _installersOnly = s.InstallersOnly;
            _includePrivate = s.IncludePrivate;
        }
        catch { /* ignore corrupt settings */ }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(
                new Settings(Account.Trim(), IncludeForks, HideWithoutReleases, IncludePrereleases, InstallersOnly, IncludePrivate)));
        }
        catch { /* settings are best-effort; the token is never saved */ }
    }
}
