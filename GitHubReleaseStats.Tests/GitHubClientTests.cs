using System.Net;
using System.Net.Http;

namespace GitHubReleaseStats.Tests;

public class GitHubClientTests
{
    private const string Repo = """{ "name": "app", "full_name": "octo/app", "fork": false, "private": true, "stargazers_count": 3, "pushed_at": "2026-01-02T03:04:05Z" }""";

    private static string Release(int id, string published, string assets = "") =>
        $$"""{ "id": {{id}}, "tag_name": "v{{id}}", "prerelease": false, "draft": false, "published_at": {{published}}, "created_at": "2026-01-01T00:00:00Z", "author": null, "assets": [{{assets}}] }""";

    [Fact]
    public async Task All_pages_of_releases_are_read_and_sorted()
    {
        var http = new FakeHttp(request =>
        {
            if (request.RequestUri!.Query.Contains("page=2"))
                return FakeHttp.Json($"[{Release(3, "\"2026-03-01T00:00:00Z\"")}]");
            var first = FakeHttp.Json($"[{Release(1, "null", """{ "name": "a", "size": 1, "download_count": 2 }, { "name": "b", "size": 1, "download_count": 9 }""")}]");
            first.Headers.Add("Link", "<https://api.github.com/x?page=2>; rel=\"next\", <https://api.github.com/x?page=2>; rel=\"last\"");
            return first;
        });
        using var client = new GitHubClient(null, http);
        var releases = await client.GetReleasesAsync("octo/app", CancellationToken.None);

        Assert.Equal(["v3", "v1"], releases.Select(r => r.Tag));
        Assert.Equal(["b", "a"], releases[1].Assets.Select(a => a.Name));     // most downloaded first
        Assert.NotNull(releases[1].PublishedAt);                              // falls back to when it was created
        Assert.Equal(2, http.Requests.Count);
    }

    [Theory]
    [InlineData("octo", "User", "user/repos?affiliation=owner")]
    [InlineData("someone", "User", "users/octo/repos?type=owner")]
    [InlineData("someone", "Organization", "orgs/octo/repos?type=all")]
    public async Task Private_repositories_are_only_asked_for_on_your_own_account(string me, string type, string expected)
    {
        var http = new FakeHttp(request => request.RequestUri!.AbsolutePath switch
        {
            "/user" => FakeHttp.Json($$"""{ "login": "{{me}}" }"""),
            "/users/octo" => FakeHttp.Json($$"""{ "login": "octo", "type": "{{type}}" }"""),
            _ => FakeHttp.Json($"[{Repo}]"),
        });
        using var client = new GitHubClient(" token ", http);
        var repo = Assert.Single(await client.GetReposAsync("octo", CancellationToken.None));

        Assert.StartsWith("https://api.github.com/" + expected, http.Requests[^1].Url);
        Assert.True(repo is { IsPrivate: true, Stars: 3, Description: null });
    }

    [Fact]
    public async Task Without_a_token_there_is_no_request_for_the_own_account()
    {
        var http = new FakeHttp(_ => throw new InvalidOperationException());
        using var client = new GitHubClient("  ", http);
        Assert.Null(await client.GetAuthenticatedLoginAsync(CancellationToken.None));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task An_exhausted_rate_limit_is_explained()
    {
        using var client = new GitHubClient(null, new FakeHttp(_ =>
        {
            var response = FakeHttp.Json("{}", HttpStatusCode.Forbidden);
            response.Headers.Add("x-ratelimit-limit", "60");
            response.Headers.Add("x-ratelimit-remaining", "0");
            response.Headers.Add("x-ratelimit-reset", "1800000000");
            return response;
        }));
        RateLimitInfo? reported = null;
        client.RateLimitChanged += info => reported = info;

        var error = await Assert.ThrowsAsync<GitHubApiException>(() => client.GetReleasesAsync("octo/app", CancellationToken.None));
        Assert.Contains("rate limit exhausted", error.Message);
        Assert.Equal((60, 0), (reported!.Limit, reported.Remaining));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.UnprocessableEntity, false)]
    public async Task Deleting_a_tag_tells_whether_it_existed(HttpStatusCode status, bool existed)
    {
        var http = new FakeHttp(_ => new HttpResponseMessage(status));
        using var client = new GitHubClient("t", http);
        Assert.Equal(existed, await client.DeleteTagAsync("octo/app", "release/v1 b", CancellationToken.None));
        Assert.Equal((HttpMethod.Delete, "https://api.github.com/repos/octo/app/git/refs/tags/release/v1%20b"), Assert.Single(http.Requests));
    }

    [Fact]
    public async Task A_refused_delete_says_what_the_token_needs()
    {
        using var client = new GitHubClient("t", new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var error = await Assert.ThrowsAsync<GitHubApiException>(() => client.DeleteReleaseAsync("octo/app", 5, CancellationToken.None));
        Assert.Contains("write access", error.Message);
        Assert.Equal(HttpStatusCode.Forbidden, error.Status);
    }
}
