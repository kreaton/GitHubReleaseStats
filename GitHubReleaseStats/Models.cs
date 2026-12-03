using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GitHubReleaseStats;

public sealed partial class AssetStats
{
    public required string Name { get; init; }
    public long Size { get; init; }
    public long Downloads { get; init; }
    public DateTime CreatedAt { get; init; }
    public string? ContentType { get; init; }
    public string? DownloadUrl { get; init; }

    /// <summary>
    /// True for files fetched by auto-updaters or used for verification rather than by people installing the app:
    /// Velopack/Squirrel (RELEASES, releases.*.json, assets.*.json, *.nupkg), electron-updater (latest*.yml, *.blockmap),
    /// checksums and signatures. Their download counts mostly reflect update checks by existing installs.
    /// </summary>
    public bool IsUpdateFile => UpdateFileRegex().IsMatch(Name);

    public string Kind => IsUpdateFile ? "Update" : "Installer";
    public string SizeText => FormatSize(Size);

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0 ? $"{bytes} B" : $"{v:0.##} {units[u]}";
    }

    [GeneratedRegex(
        @"^(RELEASES(-.*)?|(releases|assets)\..*\.json|latest(-.*)?\.ya?ml|.*\.(nupkg|blockmap|sha1|sha256|sha512|md5|sig|asc|minisig|sbom\.json|intoto\.jsonl)|.*checksums?.*\.txt|SHA\d*SUMS(\..*)?)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex UpdateFileRegex();
}

public sealed class ReleaseStats : ObservableObject
{
    /// <summary>GitHub's numeric release id, used to delete the release.</summary>
    public long Id { get; init; }
    public required string Tag { get; init; }
    public string? Name { get; init; }
    public DateTime? PublishedAt { get; init; }
    public bool IsPrerelease { get; init; }
    public bool IsDraft { get; init; }
    public string? HtmlUrl { get; init; }
    public string? Author { get; init; }
    public List<AssetStats> Assets { get; init; } = [];

    /// <summary>When true, update/metadata files are left out of <see cref="Downloads"/>.</summary>
    public bool InstallersOnly { get; set; }

    public long Downloads => Assets.Where(a => !InstallersOnly || !a.IsUpdateFile).Sum(a => a.Downloads);
    public long AllDownloads => Assets.Sum(a => a.Downloads);
    public int AssetCount => Assets.Count;
    public string DisplayName => string.IsNullOrWhiteSpace(Name) || Name == Tag ? Tag : $"{Tag} — {Name}";
    public string Kind => IsDraft ? "Draft" : IsPrerelease ? "Pre-release" : "Release";

    private double _barFraction;
    /// <summary>0..1 share relative to the most downloaded release in the same repo (for the bar chart).</summary>
    public double BarFraction { get => _barFraction; set => Set(ref _barFraction, value); }

    public void NotifyCountsChanged() => OnPropertyChanged(nameof(Downloads));
}

public sealed class RepoStats : ObservableObject
{
    public required string Name { get; init; }
    public required string FullName { get; init; }
    public string? Description { get; init; }
    public string? HtmlUrl { get; init; }
    public string? Language { get; init; }
    public bool IsFork { get; init; }
    public bool IsPrivate { get; init; }
    public bool IsArchived { get; init; }
    public int Stars { get; init; }
    public DateTime? PushedAt { get; init; }
    /// <summary>Every release GitHub returned, pre-releases included. This is what the cache stores.</summary>
    public List<ReleaseStats> AllReleases { get; set; } = [];

    /// <summary>The releases shown and counted: <see cref="AllReleases"/> minus pre-releases when they are hidden.</summary>
    [JsonIgnore]
    public List<ReleaseStats> Releases { get; private set; } = [];

    public string? Error { get; set; }

    /// <summary>Rebuilds <see cref="Releases"/> from <see cref="AllReleases"/> and notifies every derived value.</summary>
    public void ApplyPrereleaseFilter(bool includePrereleases)
    {
        Releases = includePrereleases ? [.. AllReleases] : AllReleases.Where(r => !r.IsPrerelease).ToList();
        foreach (var name in new[] { nameof(Releases), nameof(ReleaseCount), nameof(AssetCount), nameof(Downloads),
                     nameof(Latest), nameof(LatestTag), nameof(LatestDate), nameof(LatestDownloads) })
            OnPropertyChanged(name);
    }

    public int ReleaseCount => Releases.Count;
    public int AssetCount => Releases.Sum(r => r.AssetCount);
    public long Downloads => Releases.Sum(r => r.Downloads);
    public ReleaseStats? Latest => Releases
        .Where(r => !r.IsDraft && !r.IsPrerelease)
        .OrderByDescending(r => r.PublishedAt)
        .FirstOrDefault() ?? Releases.OrderByDescending(r => r.PublishedAt).FirstOrDefault();
    public string? LatestTag => Latest?.Tag;
    public DateTime? LatestDate => Latest?.PublishedAt;
    public long LatestDownloads => Latest?.Downloads ?? 0;
    public string Flags => string.Join(" ", new[]
    {
        IsPrivate ? "private" : null,
        IsFork ? "fork" : null,
        IsArchived ? "archived" : null,
        Error is null ? null : "error",
    }.Where(s => s is not null));

    private double _barFraction;
    /// <summary>0..1 share relative to the most downloaded repo (for the overview bar).</summary>
    public double BarFraction { get => _barFraction; set => Set(ref _barFraction, value); }

    /// <summary>Switches every release between counting all assets and counting installers only, and rescales the bars.</summary>
    public void SetInstallersOnly(bool installersOnly)
    {
        foreach (var r in Releases) r.InstallersOnly = installersOnly;
        long max = Releases.Count == 0 ? 0 : Releases.Max(r => r.Downloads);
        foreach (var r in Releases)
        {
            r.BarFraction = max == 0 ? 0 : (double)r.Downloads / max;
            r.NotifyCountsChanged();
        }
        OnPropertyChanged(nameof(Downloads));
        OnPropertyChanged(nameof(LatestDownloads));
    }
}
