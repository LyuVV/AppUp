using System.Net;
using System.Text;
using AppUp.GitLab;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class GitLabUpdateSourceTests
{
    private static GitLabUpdateOptions CreateOptions() => new()
    {
        Project = "group/project",
        ApiBaseAddress = new Uri("https://gitlab.test/api/v4"),
    };

    private static GitLabUpdateSource CreateSource(GitLabUpdateOptions options, HttpClient? httpClient = null)
    {
        return new GitLabUpdateSource(options, httpClient, NullLogger<GitLabUpdateSource>.Instance);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler);

    [Fact]
    public async Task GetReleases_ParsesReleasesAndAssetLinks()
    {
        const string json = """
            [
              {
                "name": "Release 2.0.0",
                "tag_name": "v2.0.0",
                "description": "Release notes.",
                "created_at": "2026-01-01T00:00:00Z",
                "released_at": "2026-02-01T00:00:00Z",
                "upcoming_release": false,
                "assets": {
                  "links": [
                    {
                      "name": "app-2.0.0-win-x64.zip",
                      "url": "https://gitlab.test/api/v4/projects/g%2Fp/packages/generic/app/2.0.0/app.zip",
                      "direct_asset_url": "https://gitlab.test/g/p/-/releases/v2.0.0/downloads/app.zip"
                    },
                    {
                      "name": "app-2.0.0-linux.tar.gz",
                      "url": "https://cdn.example.com/app.tar.gz"
                    }
                  ]
                },
                "_links": {
                  "self": "https://gitlab.test/api/v4/projects/g%2Fp/releases/v2.0.0"
                }
              }
            ]
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseInfo release = Assert.Single(releases);
        Assert.Equal("v2.0.0", release.TagName);
        Assert.Equal("Release 2.0.0", release.Name);
        Assert.Equal("Release notes.", release.Body);
        Assert.Equal("https://gitlab.test/api/v4/projects/g%2Fp/releases/v2.0.0", release.HtmlUrl);
        Assert.False(release.IsPrerelease);
        ReleaseAsset first = release.Assets[0];
        Assert.Equal("app-2.0.0-win-x64.zip", first.Name);
        Assert.Equal("https://gitlab.test/g/p/-/releases/v2.0.0/downloads/app.zip", first.DownloadUrl);
        Assert.Equal("https://cdn.example.com/app.tar.gz", release.Assets[1].DownloadUrl);
    }

    [Fact]
    public async Task GetReleases_SkipsUpcomingAndSortsByReleaseDateDescending()
    {
        const string json = """
            [
              { "tag_name": "v1.0.0", "released_at": "2026-01-01T00:00:00Z" },
              { "tag_name": "v2.0.0-rc.1", "released_at": "2026-03-01T00:00:00Z" },
              { "tag_name": "v3.0.0", "released_at": "2026-04-01T00:00:00Z", "upcoming_release": true },
              { "tag_name": "v1.5.0", "released_at": "2026-02-01T00:00:00Z" }
            ]
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["v2.0.0-rc.1", "v1.5.0", "v1.0.0"], releases.Select(release => release.TagName));
        Assert.True(releases[0].IsPrerelease);
        Assert.False(releases[1].IsPrerelease);
    }

    [Fact]
    public async Task GetReleases_HttpError_ThrowsWithStatus()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"message\":\"Not Found\"}", HttpStatusCode.NotFound);
        var source = CreateSource(CreateOptions(), CreateClient(handler));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("404", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_ThrowsWhenProjectMissing()
    {
        Assert.Throws<ArgumentException>(() => new GitLabUpdateSource(new GitLabUpdateOptions()));
    }

    [Fact]
    public async Task Request_SendsPrivateTokenFromEnvironmentAndEncodesProject()
    {
        Environment.SetEnvironmentVariable("GITLAB_TOKEN", "secret-token");
        try
        {
            string? capturedToken = null;
            Uri? capturedUri = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedUri = request.RequestUri;
                capturedToken = request.Headers.GetValues("PRIVATE-TOKEN").Single();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[]", Encoding.UTF8, "application/json"),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);

            await source.GetReleasesAsync();

            Assert.Equal("secret-token", capturedToken);
            Assert.Contains("projects/group%2Fproject/releases", capturedUri!.AbsoluteUri, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITLAB_TOKEN", null);
        }
    }

    [Fact]
    public async Task ExplicitToken_OverridesEnvironment()
    {
        Environment.SetEnvironmentVariable("GITLAB_TOKEN", "wrong");
        try
        {
            var options = CreateOptions();
            options.Token = "right";
            string? capturedToken = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedToken = request.Headers.GetValues("PRIVATE-TOKEN").Single();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[]", Encoding.UTF8, "application/json"),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(options, httpClient);

            await source.GetReleasesAsync();

            Assert.Equal("right", capturedToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITLAB_TOKEN", null);
        }
    }

    [Fact]
    public async Task DownloadAsset_WritesContentAndSendsTokenToGitLabHost()
    {
        Environment.SetEnvironmentVariable("GITLAB_TOKEN", "secret-token");
        try
        {
            byte[] payload = Encoding.UTF8.GetBytes("payload");
            string? capturedToken = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedToken = request.Headers.GetValues("PRIVATE-TOKEN").Single();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);
            var asset = new ReleaseAsset("app.zip", payload.Length, "https://gitlab.test/downloads/app.zip", "application/zip");
            string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

            DownloadResult result = await source.DownloadAssetAsync(asset, destination);

            Assert.True(result.Succeeded);
            Assert.Equal("secret-token", capturedToken);
            Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
            File.Delete(destination);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITLAB_TOKEN", null);
        }
    }

    [Fact]
    public async Task DownloadAsset_ExternalHost_DoesNotSendToken()
    {
        Environment.SetEnvironmentVariable("GITLAB_TOKEN", "secret-token");
        try
        {
            byte[] payload = Encoding.UTF8.GetBytes("payload");
            bool hasTokenHeader = true;
            var handler = new StubHttpMessageHandler(request =>
            {
                hasTokenHeader = request.Headers.Contains("PRIVATE-TOKEN");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);
            var asset = new ReleaseAsset("app.zip", payload.Length, "https://cdn.example.com/app.zip", "application/zip");
            string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

            DownloadResult result = await source.DownloadAssetAsync(asset, destination);

            Assert.True(result.Succeeded);
            Assert.False(hasTokenHeader);
            File.Delete(destination);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITLAB_TOKEN", null);
        }
    }

    [Fact]
    public async Task DownloadAsset_HttpError_ReturnsFailedResult()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"message\":\"denied\"}", HttpStatusCode.Forbidden);
        using var httpClient = CreateClient(handler);
        var source = CreateSource(CreateOptions(), httpClient);
        var asset = new ReleaseAsset("app.zip", 0, "https://gitlab.test/downloads/app.zip", "application/zip");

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
    public async Task Cancellation_IsPropagated()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson("[]")));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetReleasesAsync(cts.Token));
    }

    [Fact]
    public async Task GetReleases_PaginatesViaXNextPageHeader()
    {
        var requestedUris = new List<Uri>();
        var tokens = new List<string?>();
        var handler = new StubHttpMessageHandler(request =>
        {
            requestedUris.Add(request.RequestUri!);
            tokens.Add(request.Headers.TryGetValues("PRIVATE-TOKEN", out IEnumerable<string>? values)
                ? values.Single()
                : null);
            bool isSecondPage = request.RequestUri!.Query.Contains("&page=2", StringComparison.Ordinal);
            string json = isSecondPage
                ? """[{ "tag_name": "v2.0.0", "released_at": "2026-03-01T00:00:00Z" }]"""
                : """[{ "tag_name": "v1.0.0", "released_at": "2026-01-01T00:00:00Z" }]""";
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            if (!isSecondPage)
            {
                response.Headers.TryAddWithoutValidation("X-Next-Page", "2");
            }

            return response;
        });

        var options = CreateOptions();
        options.Token = "secret-token";
        var source = CreateSource(options, CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["v2.0.0", "v1.0.0"], releases.Select(release => release.TagName));
        Assert.Equal(2, requestedUris.Count);
        Assert.Contains("per_page=20", requestedUris[1].Query, StringComparison.Ordinal);
        Assert.Contains("page=2", requestedUris[1].Query, StringComparison.Ordinal);
        Assert.All(tokens, token => Assert.Equal("secret-token", token));
    }

    [Fact]
    public async Task GetReleases_PaginatesViaLinkHeaderAndRespectsMaxPages()
    {
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            string json = requestCount == 1
                ? """[{ "tag_name": "v1.0.0", "released_at": "2026-01-01T00:00:00Z" }]"""
                : """[{ "tag_name": "v2.0.0", "released_at": "2026-03-01T00:00:00Z" }]""";
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            response.Headers.TryAddWithoutValidation(
                "Link",
                "<https://gitlab.test/api/v4/projects/group%2Fproject/releases?per_page=20&page=2>; rel=\"next\"");
            return response;
        });

        var options = CreateOptions();
        options.MaxPages = 2;
        var source = CreateSource(options, CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["v2.0.0", "v1.0.0"], releases.Select(release => release.TagName));
        Assert.Equal(2, requestCount);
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
            response.Headers.TryAddWithoutValidation("X-Next-Page", "2");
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
            response.Headers.TryAddWithoutValidation("X-Next-Page", "2");
            return response;
        });

        var options = CreateOptions();
        options.MaxPages = 0;
        var source = CreateSource(options, CreateClient(handler));

        await source.GetReleasesAsync();

        Assert.Equal(1, requestCount);
    }
}
