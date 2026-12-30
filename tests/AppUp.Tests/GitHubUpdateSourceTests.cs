using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AppUp.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class GitHubUpdateSourceTests
{
    private static string BuildSingleReleaseJson(string tag, bool prerelease, bool draft) => $$"""
        [
          {
            "tag_name": "{{tag}}",
            "name": "Release {{tag}}",
            "html_url": "https://github.com/octocat/hello/releases/tag/{{tag}}",
            "body": "Release notes for {{tag}}.",
            "prerelease": {{prerelease.ToString().ToLowerInvariant()}},
            "draft": {{draft.ToString().ToLowerInvariant()}},
            "published_at": "2026-09-01T12:00:00Z",
            "assets": [
              {
                "name": "app-{{tag}}.zip",
                "size": 123456,
                "browser_download_url": "https://github.com/octocat/hello/releases/download/{{tag}}/app-{{tag}}.zip",
                "content_type": "application/zip"
              }
            ]
          }
        ]
        """;

    private static GitHubUpdateOptions CreateOptions() => new()
    {
        Owner = "octocat",
        Repository = "hello",
        ApiBaseAddress = new Uri("https://api.github.test"),
    };

    private static GitHubUpdateSource CreateSource(GitHubUpdateOptions options, HttpClient? httpClient = null)
    {
        return new GitHubUpdateSource(options, httpClient, NullLogger<GitHubUpdateSource>.Instance);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler);

    [Fact]
    public async Task GetReleases_ParsesReleasesAndAssets()
    {
        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(BuildSingleReleaseJson("2.1.0", false, false))));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseInfo release = Assert.Single(releases);
        Assert.Equal("2.1.0", release.TagName);
        Assert.Equal("app-2.1.0.zip", Assert.Single(release.Assets).Name);
        Assert.Equal(123456, Assert.Single(release.Assets).Size);
        Assert.False(release.IsPrerelease);
    }

    [Fact]
    public async Task DraftRelease_IsExcluded()
    {
        const string json = """
            [
              { "tag_name": "99.0.0", "prerelease": false, "draft": true, "published_at": "2026-09-01T12:00:00Z" },
              { "tag_name": "1.5.0", "prerelease": false, "draft": false, "published_at": "2026-08-01T12:00:00Z" }
            ]
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Single(releases);
        Assert.Equal("1.5.0", releases[0].TagName);
    }

    [Fact]
    public async Task GetReleases_SortsByPublishedDateDescending()
    {
        const string json = """
            [
              { "tag_name": "1.0.0", "prerelease": false, "draft": false, "published_at": "2026-01-01T12:00:00Z" },
              { "tag_name": "2.0.0", "prerelease": false, "draft": false, "published_at": "2026-05-01T12:00:00Z" },
              { "tag_name": "1.5.0", "prerelease": false, "draft": false, "published_at": "2026-03-01T12:00:00Z" }
            ]
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["2.0.0", "1.5.0", "1.0.0"], releases.Select(release => release.TagName));
    }

    [Fact]
    public async Task HttpError_ThrowsWithStatus()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"message\":\"Not Found\"}", HttpStatusCode.NotFound);
        var source = CreateSource(CreateOptions(), CreateClient(handler));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("404", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidJson_Throws()
    {
        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson("not-json")));

        await Assert.ThrowsAnyAsync<Exception>(() => source.GetReleasesAsync());
    }

    [Fact]
    public async Task Cancellation_IsPropagated()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson("[]")));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetReleasesAsync(cts.Token));
    }

    [Theory]
    [InlineData("", "repo")]
    [InlineData("owner", "")]
    public void Constructor_ThrowsWhenOwnerOrRepositoryMissing(string owner, string repository)
    {
        var options = new GitHubUpdateOptions
        {
            Owner = owner,
            Repository = repository,
        };

        Assert.Throws<ArgumentException>(() => new GitHubUpdateSource(options));
    }

    [Fact]
    public async Task Request_AppliesUserAgentAndBearerTokenFromEnvironment()
    {
        Environment.SetEnvironmentVariable("GITHUB_TOKEN", "secret-token");
        try
        {
            HttpRequestHeaders? capturedHeaders = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedHeaders = request.Headers;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(BuildSingleReleaseJson("2.0.0", false, false), Encoding.UTF8, "application/json"),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);

            await source.GetReleasesAsync();

            ProductInfoHeaderValue productInfo = httpClient.DefaultRequestHeaders.UserAgent.Single();
            Assert.Equal("AppUp", productInfo.Product?.Name);
            Assert.Equal("Bearer secret-token", capturedHeaders!.Authorization!.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITHUB_TOKEN", null);
        }
    }

    [Fact]
    public async Task ExplicitToken_OverridesEnvironment()
    {
        Environment.SetEnvironmentVariable("GITHUB_TOKEN", "wrong");
        try
        {
            var options = CreateOptions();
            options.Token = "right";

            HttpRequestHeaders? capturedHeaders = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedHeaders = request.Headers;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(BuildSingleReleaseJson("2.0.0", false, false), Encoding.UTF8, "application/json"),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(options, httpClient);

            await source.GetReleasesAsync();

            Assert.Equal("Bearer right", capturedHeaders!.Authorization!.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITHUB_TOKEN", null);
        }
    }

    [Fact]
    public async Task NoToken_NoAuthorizationHeader()
    {
        Environment.SetEnvironmentVariable("GITHUB_TOKEN", null);

        HttpRequestHeaders? capturedHeaders = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            capturedHeaders = request.Headers;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            };
        });

        using var httpClient = CreateClient(handler);
        var source = CreateSource(CreateOptions(), httpClient);

        await source.GetReleasesAsync();

        Assert.Null(capturedHeaders!.Authorization);
    }

    [Fact]
    public async Task DownloadAsset_WritesContentAndSendsAuthorization()
    {
        Environment.SetEnvironmentVariable("GITHUB_TOKEN", "secret-token");
        try
        {
            byte[] payload = Encoding.UTF8.GetBytes("payload");
            HttpRequestHeaders? capturedHeaders = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedHeaders = request.Headers;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);
            var asset = new ReleaseAsset("app.zip", payload.Length, "https://github.test/download/app.zip", "application/zip");
            string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

            DownloadResult result = await source.DownloadAssetAsync(asset, destination);

            Assert.True(result.Succeeded);
            Assert.Equal("Bearer secret-token", capturedHeaders!.Authorization!.ToString());
            Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
            File.Delete(destination);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITHUB_TOKEN", null);
        }
    }

    [Fact]
    public async Task DownloadAsset_HttpError_ReturnsFailedResult()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"message\":\"nope\"}", HttpStatusCode.Forbidden);
        using var httpClient = CreateClient(handler);
        var source = CreateSource(CreateOptions(), httpClient);
        var asset = new ReleaseAsset("app.zip", 0, "https://github.test/download/app.zip", "application/zip");

        DownloadResult result = await source.DownloadAssetAsync(asset, "unused.zip");

        Assert.False(result.Succeeded);
        Assert.Contains("403", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DownloadAsset_WithoutUrl_ReturnsFailedResult()
    {
        using var httpClient = CreateClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var source = CreateSource(CreateOptions(), httpClient);
        var asset = new ReleaseAsset("app.zip", 0, null, null);

        DownloadResult result = await source.DownloadAssetAsync(asset, "unused.zip");

        Assert.False(result.Succeeded);
        Assert.Contains("no download URL", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadAsset_HashMismatch_FailsAndDeletesFile()
    {
        byte[] payload = Encoding.UTF8.GetBytes("payload");
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload),
        });

        using var httpClient = CreateClient(handler);
        var source = CreateSource(CreateOptions(), httpClient);
        var asset = new ReleaseAsset("app.zip", payload.Length, "https://github.test/download/app.zip", "application/zip", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
        string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

        DownloadResult result = await source.DownloadAssetAsync(asset, destination);

        Assert.False(result.Succeeded);
        Assert.Contains("SHA-256", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task GetReleases_PaginatesViaLinkHeaderAndSortsAcrossPages()
    {
        var requestedUris = new List<Uri>();
        var authorizations = new List<string?>();
        var handler = new StubHttpMessageHandler(request =>
        {
            requestedUris.Add(request.RequestUri!);
            authorizations.Add(request.Headers.Authorization?.ToString());
            bool isSecondPage = request.RequestUri!.Query.Contains("&page=2", StringComparison.Ordinal);
            string json = isSecondPage
                ? """[{ "tag_name": "2.0.0", "draft": false, "prerelease": false, "published_at": "2026-03-01T12:00:00Z" }]"""
                : """[{ "tag_name": "1.0.0", "draft": false, "prerelease": false, "published_at": "2026-01-01T12:00:00Z" }]""";
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            if (!isSecondPage)
            {
                response.Headers.TryAddWithoutValidation(
                    "Link",
                    "<https://api.github.test/repos/octocat/hello/releases?per_page=20&page=2>; rel=\"next\", <https://api.github.test/repos/octocat/hello/releases?per_page=20&page=5>; rel=\"last\"");
            }

            return response;
        });

        var options = CreateOptions();
        options.Token = "secret-token";
        var source = CreateSource(options, CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["2.0.0", "1.0.0"], releases.Select(release => release.TagName));
        Assert.Equal(2, requestedUris.Count);
        Assert.Contains("page=2", requestedUris[1].Query, StringComparison.Ordinal);
        Assert.All(authorizations, value => Assert.Equal("Bearer secret-token", value));
    }

    [Fact]
    public async Task GetReleases_StopsAtMaxPages()
    {
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            };
            response.Headers.TryAddWithoutValidation("Link", "<https://api.github.test/next>; rel=\"next\"");
            return response;
        });

        var options = CreateOptions();
        options.MaxPages = 2;
        var source = CreateSource(options, CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Empty(releases);
        Assert.Equal(2, requestCount);
    }

    [Fact]
    public async Task GetReleases_PaginatedRequestError_ThrowsWithStatus()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            bool isSecondPage = request.RequestUri!.Query.Contains("&page=2", StringComparison.Ordinal);
            if (isSecondPage)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("{\"message\":\"boom\"}", Encoding.UTF8, "application/json"),
                };
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            };
            response.Headers.TryAddWithoutValidation(
                "Link",
                "<https://api.github.test/repos/octocat/hello/releases?per_page=20&page=2>; rel=\"next\"");
            return response;
        });

        var source = CreateSource(CreateOptions(), CreateClient(handler));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("500", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetReleases_NonPositiveMaxPagesRequestsSinglePage()
    {
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            };
            response.Headers.TryAddWithoutValidation("Link", "<https://api.github.test/next>; rel=\"next\"");
            return response;
        });

        var options = CreateOptions();
        options.MaxPages = 0;
        var source = CreateSource(options, CreateClient(handler));

        await source.GetReleasesAsync();

        Assert.Equal(1, requestCount);
    }

    [Fact]
    public async Task GetReleases_PaginatesViaXNextPageHeader()
    {
        var requestedUris = new List<Uri>();
        var handler = new StubHttpMessageHandler(request =>
        {
            requestedUris.Add(request.RequestUri!);
            bool isSecondPage = request.RequestUri!.Query.Contains("&page=2", StringComparison.Ordinal);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            };
            if (!isSecondPage)
            {
                response.Headers.TryAddWithoutValidation("X-Next-Page", "2");
            }

            return response;
        });

        var source = CreateSource(CreateOptions(), CreateClient(handler));

        await source.GetReleasesAsync();

        Assert.Equal(2, requestedUris.Count);
        Assert.Contains("page=2", requestedUris[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetReleases_CrossOriginNextLink_IsNotFollowed()
    {
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            };
            response.Headers.TryAddWithoutValidation("Link", "<https://evil.example.test/next>; rel=\"next\"");
            return response;
        });

        var options = CreateOptions();
        options.Token = "secret-token";
        var source = CreateSource(options, CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Empty(releases);
        Assert.Equal(1, requestCount);
    }
}
