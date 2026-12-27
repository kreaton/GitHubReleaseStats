using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitHubReleaseStats;

public sealed record RateLimitInfo(int Limit, int Remaining, DateTimeOffset Reset);

public sealed class GitHubApiException(string message, HttpStatusCode status) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>Minimal GitHub REST client for repos and releases, with Link-header pagination.</summary>
public sealed partial class GitHubClient : IDisposable
{
    private readonly HttpClient _http;

    public RateLimitInfo? RateLimit { get; private set; }
    public event Action<RateLimitInfo>? RateLimitChanged;
    public bool IsAuthenticated { get; }

    public GitHubClient(string? token) : this(token, new HttpClientHandler()) { }

    internal GitHubClient(string? token, HttpMessageHandler handler)
    {
        _http = new HttpClient(handler) { BaseAddress = new Uri("https://api.github.com/") };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GitHubReleaseStats", "1.0"));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        if (!string.IsNullOrWhiteSpace(token))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
            IsAuthenticated = true;
        }
    }

    /// <summary>Tries GITHUB_TOKEN / GH_TOKEN, then `gh auth token`. Returns null if none found.</summary>
    public static string? DiscoverToken()
    {
        foreach (var name in new[] { "GITHUB_TOKEN", "GH_TOKEN" })
        {
            var v = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        try
        {
            using var p = Process.Start(new ProcessStartInfo("gh", "auth token")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEnd().Trim();
            if (!p.WaitForExit(5000)) { p.Kill(); return null; }
            return p.ExitCode == 0 && output.Length > 0 ? output : null;
        }
        catch
        {
            return null; // gh not installed
        }
    }

    public async Task<string?> GetAuthenticatedLoginAsync(CancellationToken ct)
    {
        if (!IsAuthenticated) return null;
        using var doc = await GetJsonAsync("user", ct);
        return doc.RootElement.GetProperty("login").GetString();
    }

    /// <summary>Returns "User" or "Organization".</summary>
    public async Task<(string Login, string Type)> GetOwnerAsync(string owner, CancellationToken ct)
    {
        using var doc = await GetJsonAsync($"users/{Uri.EscapeDataString(owner)}", ct);
        var root = doc.RootElement;
        return (root.GetProperty("login").GetString()!, root.GetProperty("type").GetString()!);
    }

    public async Task<List<RepoStats>> GetReposAsync(string owner, CancellationToken ct)
    {
        var (login, type) = await GetOwnerAsync(owner, ct);
        var me = await GetAuthenticatedLoginAsync(ct);

        // When the token belongs to the account owner, /user/repos also returns private repos.
        string url = string.Equals(me, login, StringComparison.OrdinalIgnoreCase)
            ? "user/repos?affiliation=owner&per_page=100&sort=pushed"
            : type == "Organization"
                ? $"orgs/{login}/repos?type=all&per_page=100&sort=pushed"
                : $"users/{login}/repos?type=owner&per_page=100&sort=pushed";

        var repos = new List<RepoStats>();
        await foreach (var el in GetPagedAsync(url, ct))
        {
            repos.Add(new RepoStats
            {
                Name = el.GetProperty("name").GetString()!,
                FullName = el.GetProperty("full_name").GetString()!,
                Description = el.GetStringOrNull("description"),
                HtmlUrl = el.GetStringOrNull("html_url"),
                Language = el.GetStringOrNull("language"),
                IsFork = el.GetProperty("fork").GetBoolean(),
                IsPrivate = el.GetProperty("private").GetBoolean(),
                IsArchived = el.TryGetProperty("archived", out var a) && a.GetBoolean(),
                Stars = el.GetProperty("stargazers_count").GetInt32(),
                PushedAt = el.GetDateOrNull("pushed_at"),
            });
        }
        return repos;
    }

    public async Task<List<ReleaseStats>> GetReleasesAsync(string fullName, CancellationToken ct)
    {
        var releases = new List<ReleaseStats>();
        await foreach (var el in GetPagedAsync($"repos/{fullName}/releases?per_page=100", ct))
        {
            var assets = new List<AssetStats>();
            if (el.TryGetProperty("assets", out var arr))
            {
                foreach (var a in arr.EnumerateArray())
                {
                    assets.Add(new AssetStats
                    {
                        Name = a.GetProperty("name").GetString()!,
                        Size = a.GetProperty("size").GetInt64(),
                        Downloads = a.GetProperty("download_count").GetInt64(),
                        CreatedAt = a.GetDateOrNull("created_at") ?? default,
                        ContentType = a.GetStringOrNull("content_type"),
                        DownloadUrl = a.GetStringOrNull("browser_download_url"),
                    });
                }
            }
            releases.Add(new ReleaseStats
            {
                Id = el.GetProperty("id").GetInt64(),
                Tag = el.GetStringOrNull("tag_name") ?? "(untagged)",
                Name = el.GetStringOrNull("name"),
                PublishedAt = el.GetDateOrNull("published_at") ?? el.GetDateOrNull("created_at"),
                IsPrerelease = el.GetProperty("prerelease").GetBoolean(),
                IsDraft = el.GetProperty("draft").GetBoolean(),
                HtmlUrl = el.GetStringOrNull("html_url"),
                Author = el.TryGetProperty("author", out var au) && au.ValueKind == JsonValueKind.Object
                    ? au.GetStringOrNull("login") : null,
                Assets = assets.OrderByDescending(x => x.Downloads).ToList(),
            });
        }
        return releases.OrderByDescending(r => r.PublishedAt).ToList();
    }

    /// <summary>Deletes a release (not its git tag). Needs a token with write access to the repository.</summary>
    public async Task DeleteReleaseAsync(string fullName, long releaseId, CancellationToken ct)
    {
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"repos/{fullName}/releases/{releaseId}"), ct);
    }

    /// <summary>
    /// Deletes the git tag. Returns false when it did not exist, which is normal for a draft that was never published.
    /// </summary>
    public async Task<bool> DeleteTagAsync(string fullName, string tag, CancellationToken ct)
    {
        var refPath = string.Join("/", tag.Split('/').Select(Uri.EscapeDataString));
        try
        {
            using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"repos/{fullName}/git/refs/tags/{refPath}"), ct);
            return true;
        }
        catch (GitHubApiException ex) when (ex.Status is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
        {
            return false;
        }
    }

    private async IAsyncEnumerable<JsonElement> GetPagedAsync(
        string url, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        string? next = url;
        while (next is not null)
        {
            using var response = await SendAsync(next, ct);
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            foreach (var el in doc.RootElement.EnumerateArray())
                yield return el.Clone();
            next = ParseNextLink(response);
        }
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var response = await SendAsync(url, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, url), ct);

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var _ = request;
        var response = await _http.SendAsync(request, ct);
        UpdateRateLimit(response);
        if (response.IsSuccessStatusCode) return response;

        var body = await response.Content.ReadAsStringAsync(ct);
        response.Dispose();
        string message = response.StatusCode switch
        {
            HttpStatusCode.NotFound => "Not found (check the account name, or the token lacks access).",
            HttpStatusCode.Forbidden when request.Method == HttpMethod.Delete =>
                "GitHub refused the delete (403). The token needs write access to the repository.",
            HttpStatusCode.Unauthorized => "The token was rejected (401). Check that it is valid.",
            HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests when RateLimit?.Remaining == 0 =>
                $"GitHub API rate limit exhausted. Resets at {RateLimit!.Reset.LocalDateTime:t}. Add a token for 5,000 requests/hour.",
            _ => $"GitHub returned {(int)response.StatusCode} {response.StatusCode}: {Truncate(body, 300)}",
        };
        throw new GitHubApiException(message, response.StatusCode);
    }

    private void UpdateRateLimit(HttpResponseMessage r)
    {
        if (r.Headers.TryGetValues("x-ratelimit-limit", out var l) &&
            r.Headers.TryGetValues("x-ratelimit-remaining", out var rem) &&
            r.Headers.TryGetValues("x-ratelimit-reset", out var reset) &&
            int.TryParse(l.First(), out var limit) &&
            int.TryParse(rem.First(), out var remaining) &&
            long.TryParse(reset.First(), out var resetUnix))
        {
            RateLimit = new RateLimitInfo(limit, remaining, DateTimeOffset.FromUnixTimeSeconds(resetUnix));
            RateLimitChanged?.Invoke(RateLimit);
        }
    }

    private static string? ParseNextLink(HttpResponseMessage r)
    {
        if (!r.Headers.TryGetValues("Link", out var values)) return null;
        var m = NextLinkRegex().Match(string.Join(",", values));
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    [GeneratedRegex("<([^>]+)>;\\s*rel=\"next\"")]
    private static partial Regex NextLinkRegex();

    public void Dispose() => _http.Dispose();
}

internal static class JsonExtensions
{
    public static string? GetStringOrNull(this JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    public static DateTime? GetDateOrNull(this JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && p.TryGetDateTime(out var d)
            ? d.ToLocalTime() : null;
}
