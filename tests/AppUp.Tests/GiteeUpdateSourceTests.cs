using System.Net;
using System.Text;
using AppUp.Gitee;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class GiteeUpdateSourceTests
{
    private static GiteeUpdateOptions CreateOptions() => new()
    {
        Owner = "owner",
        Repository = "repo",
        ApiBaseAddress = new Uri("https://gitee.test/api/v5"),
    };

    private static GiteeUpdateSource CreateSource(GiteeUpdateOptions options, HttpClient? httpClient = null)
    {
        return new GiteeUpdateSource(options, httpClient, NullLogger<GiteeUpdateSource>.Instance);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler);

    [Fact]
    public async Task GetReleases_ParsesReleasesAssetsAndSortsByCreatedAtDescending()
    {
        const string json = """
            [
              {
                "id": 1,
                "tag_name": "v1.0.0",
                "name": "Release 1.0.0",
                "body": "Release notes 1.",
                "prerelease": false,
                "created_at": "2026-01-01T00:00:00+08:00",
                "assets": [
                  {
                    "name": "v1.0.0.zip",
                    "browser_download_url": "https://gitee.test/owner/repo/archive/refs/tags/v1.0.0.zip"
                  }
                ]
              },
              {
                "id": 2,
                "tag_name": "v2.0.0",
                "name": "Release 2.0.0",
                "body": "Release notes 2.",
                "prerelease": true,
                "created_at": "2026-03-01T00:00:00+08:00",
                "assets": [
                  {
                    "name": "app-2.0.0-win-x64.zip",
                    "browser_download_url": "https://gitee.test/owner/repo/releases/download/v2.0.0/app.zip"
                  }
                ]
              },
              {
                "id": 3,
                "tag_name": "v9.0.0",
                "draft": true,
                "created_at": "2026-04-01T00:00:00+08:00"
              }
            ]
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["v2.0.0", "v1.0.0"], releases.Select(release => release.TagName));
        ReleaseInfo latest = releases[0];
        Assert.Equal("Release 2.0.0", latest.Name);
        Assert.Equal("Release notes 2.", latest.Body);
        Assert.True(latest.IsPrerelease);
        ReleaseAsset asset = Assert.Single(latest.Assets);
        Assert.Equal("app-2.0.0-win-x64.zip", asset.Name);
        Assert.Equal("https://gitee.test/owner/repo/releases/download/v2.0.0/app.zip", asset.DownloadUrl);
    }

    [Fact]
    public async Task Request_SendsTokenFromEnvironmentAndDirectionQuery()
    {
        Environment.SetEnvironmentVariable("GITEE_TOKEN", "secret-token");
        try
        {
            string? capturedAuthorization = null;
            Uri? capturedUri = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedAuthorization = request.Headers.Authorization?.ToString();
                capturedUri = request.RequestUri;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[]", Encoding.UTF8, "application/json"),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);

            await source.GetReleasesAsync();

            Assert.Equal("token secret-token", capturedAuthorization);
            Assert.Contains("/repos/owner/repo/releases?per_page=20&direction=desc", capturedUri!.AbsoluteUri, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITEE_TOKEN", null);
        }
    }

    [Fact]
    public async Task ExplicitToken_OverridesEnvironment()
    {
        Environment.SetEnvironmentVariable("GITEE_TOKEN", "wrong");
        try
        {
            var options = CreateOptions();
            options.Token = "right";
            string? capturedAuthorization = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedAuthorization = request.Headers.Authorization?.ToString();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[]", Encoding.UTF8, "application/json"),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(options, httpClient);

            await source.GetReleasesAsync();

            Assert.Equal("token right", capturedAuthorization);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITEE_TOKEN", null);
        }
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

    [Theory]
    [InlineData("", "repo")]
    [InlineData("owner", "")]
    public void Constructor_ThrowsWhenOwnerOrRepositoryMissing(string owner, string repository)
    {
        var options = new GiteeUpdateOptions
        {
            Owner = owner,
            Repository = repository,
        };

        Assert.Throws<ArgumentException>(() => new GiteeUpdateSource(options));
    }

    [Fact]
    public async Task DownloadAsset_WritesContentAndSendsTokenToGiteeHost()
    {
        byte[] payload = Encoding.UTF8.GetBytes("payload");
        string? capturedAuthorization = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            capturedAuthorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            };
        });

        var options = CreateOptions();
        options.Token = "secret-token";
        using var httpClient = CreateClient(handler);
        var source = CreateSource(options, httpClient);
        var asset = new ReleaseAsset("app.zip", payload.Length, "https://gitee.test/download/app.zip", "application/zip");
        string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

        DownloadResult result = await source.DownloadAssetAsync(asset, destination);

        Assert.True(result.Succeeded);
        Assert.Equal("token secret-token", capturedAuthorization);
        Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
        File.Delete(destination);
    }

    [Fact]
    public async Task DownloadAsset_ExternalHost_DoesNotSendToken()
    {
        byte[] payload = Encoding.UTF8.GetBytes("payload");
        bool hasAuthorization = true;
        var handler = new StubHttpMessageHandler(request =>
        {
            hasAuthorization = request.Headers.Authorization is not null;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            };
        });

        var options = CreateOptions();
        options.Token = "secret-token";
        using var httpClient = CreateClient(handler);
        var source = CreateSource(options, httpClient);
        var asset = new ReleaseAsset("app.zip", payload.Length, "https://cdn.example.com/app.zip", null);
        string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

        DownloadResult result = await source.DownloadAssetAsync(asset, destination);

        Assert.True(result.Succeeded);
        Assert.False(hasAuthorization);
        File.Delete(destination);
    }

    [Fact]
    public async Task DownloadAsset_HttpError_ReturnsFailedResult()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"message\":\"denied\"}", HttpStatusCode.Forbidden);
        using var httpClient = CreateClient(handler);
        var source = CreateSource(CreateOptions(), httpClient);
        var asset = new ReleaseAsset("app.zip", 0, "https://gitee.test/download/app.zip", null);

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
    public async Task GetReleases_PaginatesViaLinkHeaderAndSendsTokenToAllPages()
    {
        var requestedUris = new List<Uri>();
        var authorizations = new List<string?>();
        var handler = new StubHttpMessageHandler(request =>
        {
            requestedUris.Add(request.RequestUri!);
            authorizations.Add(request.Headers.Authorization?.ToString());
            bool isSecondPage = request.RequestUri!.Query.Contains("&page=2", StringComparison.Ordinal);
            string json = isSecondPage
                ? """[{ "tag_name": "v2.0.0", "draft": false, "created_at": "2026-03-01T00:00:00Z" }]"""
                : """[{ "tag_name": "v1.0.0", "draft": false, "created_at": "2026-01-01T00:00:00Z" }]""";
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            if (!isSecondPage)
            {
                response.Headers.TryAddWithoutValidation(
                    "Link",
                    "<https://gitee.test/api/v5/repos/owner/repo/releases?per_page=20&direction=desc&page=2>; rel=\"next\"");
            }

            return response;
        });

        var options = CreateOptions();
        options.Token = "secret-token";
        var source = CreateSource(options, CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["v2.0.0", "v1.0.0"], releases.Select(release => release.TagName));
        Assert.Equal(2, requestedUris.Count);
        Assert.Contains("page=2", requestedUris[1].Query, StringComparison.Ordinal);
        Assert.All(authorizations, value => Assert.Equal("token secret-token", value));
    }

    [Fact]
    public async Task GetReleases_PaginatesViaXNextPageHeaderAndRespectsMaxPages()
    {
        var requestedUris = new List<Uri>();
        var handler = new StubHttpMessageHandler(request =>
        {
            requestedUris.Add(request.RequestUri!);
            bool isSecondPage = request.RequestUri!.Query.Contains("&page=2", StringComparison.Ordinal);
            string json = isSecondPage
                ? """[{ "tag_name": "v2.0.0", "draft": false, "created_at": "2026-03-01T00:00:00Z" }]"""
                : """[{ "tag_name": "v1.0.0", "draft": false, "created_at": "2026-01-01T00:00:00Z" }]""";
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
        options.MaxPages = 2;
        var source = CreateSource(options, CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["v2.0.0", "v1.0.0"], releases.Select(release => release.TagName));
        Assert.Equal(2, requestedUris.Count);
        Assert.Contains("per_page=20", requestedUris[1].Query, StringComparison.Ordinal);
        Assert.Contains("direction=desc", requestedUris[1].Query, StringComparison.Ordinal);
        Assert.Contains("page=2", requestedUris[1].Query, StringComparison.Ordinal);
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
            response.Headers.TryAddWithoutValidation("Link", "<https://gitee.test/next>; rel=\"next\"");
            return response;
        });

        var options = CreateOptions();
        options.MaxPages = 0;
        var source = CreateSource(options, CreateClient(handler));

        await source.GetReleasesAsync();

        Assert.Equal(1, requestCount);
    }
}
