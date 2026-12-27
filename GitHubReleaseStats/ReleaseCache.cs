using System.IO;
using System.Text.Json;

namespace GitHubReleaseStats;

/// <summary>
/// The last fetch for one account, kept on disk so that opening the app or pressing Fetch costs no API calls.
/// Only the Refresh button goes back to GitHub.
/// </summary>
public sealed class CachedFetch
{
    public required string Account { get; init; }
    public DateTime FetchedAt { get; init; }
    /// <summary>Whether a token was used: without one, private repos are missing.</summary>
    public bool Authenticated { get; init; }
    /// <summary>Whether forks were queried for releases.</summary>
    public bool ForksIncluded { get; init; }
    public List<RepoStats> Repos { get; init; } = [];
}

public static class ReleaseCache
{
    internal static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitHubReleaseStats", "cache");

    private static readonly JsonSerializerOptions Options = new()
    {
        IgnoreReadOnlyProperties = true, // computed totals are rebuilt on load
        WriteIndented = false,
    };

    private static string PathFor(string account)
    {
        var safe = string.Concat(account.Trim().ToLowerInvariant().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return Path.Combine(Folder, safe + ".json");
    }

    public static CachedFetch? Load(string account)
    {
        try
        {
            var path = PathFor(account);
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<CachedFetch>(stream, Options);
        }
        catch
        {
            return null; // a corrupt or outdated cache just means a fresh fetch
        }
    }

    public static void Save(CachedFetch fetch)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = PathFor(fetch.Account);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(fetch, Options));
            File.Move(tmp, path, overwrite: true);
        }
        catch { /* the cache is best-effort */ }
    }
}
