using System.Net;
using System.Text;
using AppUp.Bitbucket;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class BitbucketUpdateSourceTests
{
    private const string TagsJson = """
        {
          "values": [
            {
              "name": "myapp-1.0.0",
              "date": "2026-01-01T00:00:00Z",
              "message": "Release 1.",
              "links": { "html": { "href": "https://bitbucket.org/ws/repo/commits/myapp-1.0.0" } }
            },
            {
              "name": "myapp-2.0.0",
              "date": "2026-03-01T00:00:00Z",
              "message": "Release 2.",
              "links": { "html": { "href": "https://bitbucket.org/ws/repo/commits/myapp-2.0.0" } }
            }
          ]
        }
        """;

    private const string DownloadsJson = """
        {
          "values": [
            {
              "name": "myapp-2.0.0-win-x64.zip",
              "size": 123,
              "links": {
                "self": {
                  "href": "https://api.bitbucket.test/2.0/repositories/ws/repo/downloads/myapp-2.0.0-win-x64.zip"
                }
              }
            }
          ]
        }
        """;

    private static BitbucketUpdateOptions CreateOptions() => new()
    {
        Workspace = "ws",
        Repository = "repo",
        ApiBaseAddress = new Uri("https://api.bitbucket.test/2.0"),
    };

    private static BitbucketUpdateSource CreateSource(BitbucketUpdateOptions options, HttpClient? httpClient = null)
    {
        return new BitbucketUpdateSource(options, httpClient, NullLogger<BitbucketUpdateSource>.Instance);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler);

    private static StubHttpMessageHandler CreateHandler(
        string tagsJson,
        string downloadsJson,
        Action<HttpRequestMessage>? capture = null)
    {
        return new StubHttpMessageHandler(request =>
        {
            capture?.Invoke(request);
            string path = request.RequestUri!.AbsolutePath;
            string json = path.EndsWith("/refs/tags", StringComparison.Ordinal) ? tagsJson : downloadsJson;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });
    }

    [Fact]
    public async Task GetReleases_ParsesTagsAndDownloads()
    {
        var source = CreateSource(CreateOptions(), CreateClient(CreateHandler(TagsJson, DownloadsJson)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["myapp-2.0.0", "myapp-1.0.0"], releases.Select(release => release.TagName));
        ReleaseInfo latest = releases[0];
        Assert.Equal("Release 2.", latest.Body);
        Assert.Equal("https://bitbucket.org/ws/repo/commits/myapp-2.0.0", latest.HtmlUrl);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), latest.PublishedAt);
        ReleaseAsset asset = Assert.Single(latest.Assets);
        Assert.Equal("myapp-2.0.0-win-x64.zip", asset.Name);
        Assert.Equal(123, asset.Size);
        Assert.Equal(
            "https://api.bitbucket.test/2.0/repositories/ws/repo/downloads/myapp-2.0.0-win-x64.zip",
            asset.DownloadUrl);
    }

    [Fact]
    public async Task GetReleases_DownloadWithoutSelfLink_UsesApiDownloadUrl()
    {
        const string downloads = """
            {
              "values": [
                { "name": "myapp-2.0.0.zip", "size": 42 }
              ]
            }
            """;
        var source = CreateSource(CreateOptions(), CreateClient(CreateHandler(TagsJson, downloads)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseAsset asset = Assert.Single(releases[0].Assets);
        Assert.Equal("https://api.bitbucket.test/2.0/repositories/ws/repo/downloads/myapp-2.0.0.zip", asset.DownloadUrl);
    }

    [Fact]
    public async Task GetReleases_FallsBackToTargetDateAndMessage()
    {
        const string tags = """
            {
              "values": [
                {
                  "name": "myapp-2.0.0",
                  "target": {
                    "date": "2026-03-01T00:00:00Z",
                    "message": "Release 2."
                  }
                }
              ]
            }
            """;
        var source = CreateSource(CreateOptions(), CreateClient(CreateHandler(tags, "{\"values\":[]}")));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseInfo release = Assert.Single(releases);
        Assert.Equal("Release 2.", release.Body);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), release.PublishedAt);
    }

    [Fact]
    public async Task GetReleases_PrereleaseTag_IsMarkedPrerelease()
    {
        const string tags = """
            {
              "values": [
                { "name": "v2.0.0-rc.1", "date": "2026-03-01T00:00:00Z" }
              ]
            }
            """;
        var source = CreateSource(CreateOptions(), CreateClient(CreateHandler(tags, "{\"values\":[]}")));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.True(Assert.Single(releases).IsPrerelease);
    }

    [Fact]
    public async Task GetReleases_HttpError_ThrowsWithStatus()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"error\":{\"message\":\"denied\"}}", HttpStatusCode.Forbidden);
        var source = CreateSource(CreateOptions(), CreateClient(handler));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("403", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "repo")]
    [InlineData("ws", "")]
    public void Constructor_ThrowsWhenWorkspaceOrRepositoryMissing(string workspace, string repository)
    {
        var options = new BitbucketUpdateOptions
        {
            Workspace = workspace,
            Repository = repository,
        };

        Assert.Throws<ArgumentException>(() => new BitbucketUpdateSource(options));
    }

    [Fact]
    public async Task Request_SendsBearerTokenFromEnvironment()
    {
        Environment.SetEnvironmentVariable("BITBUCKET_TOKEN", "secret-token");
        try
        {
            string? capturedAuthorization = null;
            var handler = CreateHandler(TagsJson, DownloadsJson, request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/refs/tags", StringComparison.Ordinal))
                {
                    capturedAuthorization = request.Headers.Authorization?.ToString();
                }
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);

            await source.GetReleasesAsync();

            Assert.Equal("Bearer secret-token", capturedAuthorization);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BITBUCKET_TOKEN", null);
        }
    }

    [Fact]
    public async Task Username_UsesBasicAuthenticationWithExplicitToken()
    {
        Environment.SetEnvironmentVariable("BITBUCKET_TOKEN", "wrong");
        try
        {
            var options = CreateOptions();
            options.Username = "user";
            options.Token = "password";
            string? capturedScheme = null;
            string? capturedParameter = null;
            var handler = CreateHandler(TagsJson, DownloadsJson, request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/refs/tags", StringComparison.Ordinal))
                {
                    capturedScheme = request.Headers.Authorization?.Scheme;
                    capturedParameter = request.Headers.Authorization?.Parameter;
                }
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(options, httpClient);

            await source.GetReleasesAsync();

            Assert.Equal("Basic", capturedScheme);
            Assert.Equal(
                Convert.ToBase64String(Encoding.UTF8.GetBytes("user:password")),
                capturedParameter);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BITBUCKET_TOKEN", null);
        }
    }

    [Fact]
    public async Task DownloadAsset_SendsAuthorizationToApiHostAndWritesContent()
    {
        Environment.SetEnvironmentVariable("BITBUCKET_TOKEN", "secret-token");
        try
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

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);
            var asset = new ReleaseAsset(
                "app.zip",
                payload.Length,
                "https://api.bitbucket.test/2.0/repositories/ws/repo/downloads/app.zip",
                "application/zip");
            string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

            DownloadResult result = await source.DownloadAssetAsync(asset, destination);

            Assert.True(result.Succeeded);
            Assert.Equal("Bearer secret-token", capturedAuthorization);
            Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
            File.Delete(destination);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BITBUCKET_TOKEN", null);
        }
    }

    [Fact]
    public async Task DownloadAsset_ExternalHost_DoesNotSendAuthorization()
    {
        Environment.SetEnvironmentVariable("BITBUCKET_TOKEN", "secret-token");
        try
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

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);
            var asset = new ReleaseAsset("app.zip", payload.Length, "https://cdn.example.com/app.zip", null);
            string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

            DownloadResult result = await source.DownloadAssetAsync(asset, destination);

            Assert.True(result.Succeeded);
            Assert.False(hasAuthorization);
            File.Delete(destination);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BITBUCKET_TOKEN", null);
        }
    }

    [Fact]
    public async Task DownloadAsset_HttpError_ReturnsFailedResult()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"error\":\"denied\"}", HttpStatusCode.Forbidden);
        using var httpClient = CreateClient(handler);
        var source = CreateSource(CreateOptions(), httpClient);
        var asset = new ReleaseAsset("app.zip", 0, "https://api.bitbucket.test/2.0/downloads/app.zip", null);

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
    public async Task GetReleases_PaginatesTagsAndDownloadsViaNextLinks()
    {
        const string firstDownloads = """
            {
              "values": [ { "name": "myapp-1.0.0-win-x64.zip", "size": 10 } ],
              "next": "https://api.bitbucket.test/2.0/repositories/ws/repo/downloads?pagelen=100&page=2"
            }
            """;
        const string secondDownloads = """
            {
              "values": [ { "name": "myapp-2.0.0-win-x64.zip", "size": 20 } ]
            }
            """;
        const string firstTags = """
            {
              "values": [ { "name": "myapp-1.0.0", "date": "2026-01-01T00:00:00Z" } ],
              "next": "https://api.bitbucket.test/2.0/repositories/ws/repo/refs/tags?pagelen=20&page=2"
            }
            """;
        const string secondTags = """
            {
              "values": [ { "name": "myapp-2.0.0", "date": "2026-03-01T00:00:00Z" } ]
            }
            """;
        var requestedUris = new List<Uri>();
        var handler = new StubHttpMessageHandler(request =>
        {
            Uri uri = request.RequestUri!;
            requestedUris.Add(uri);
            bool isSecondPage = uri.Query.Contains("&page=2", StringComparison.Ordinal);
            bool isTags = uri.AbsolutePath.EndsWith("/refs/tags", StringComparison.Ordinal);
            string json = isTags
                ? (isSecondPage ? secondTags : firstTags)
                : (isSecondPage ? secondDownloads : firstDownloads);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });

        var source = CreateSource(CreateOptions(), CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["myapp-2.0.0", "myapp-1.0.0"], releases.Select(release => release.TagName));
        Assert.All(
            releases,
            release =>
            {
                Assert.Equal(2, release.Assets.Count);
                Assert.Contains(release.Assets, asset => asset.Name == "myapp-1.0.0-win-x64.zip");
                Assert.Contains(release.Assets, asset => asset.Name == "myapp-2.0.0-win-x64.zip");
            });
        Assert.Equal(4, requestedUris.Count);
        Assert.Equal(
            2,
            requestedUris.Count(uri => uri.AbsolutePath.EndsWith("/downloads", StringComparison.Ordinal)));
        Assert.Equal(
            2,
            requestedUris.Count(uri => uri.AbsolutePath.EndsWith("/refs/tags", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task GetReleases_RespectsMaxPagesForTagsAndDownloads()
    {
        int downloadRequests = 0;
        int tagRequests = 0;
        var handler = new StubHttpMessageHandler(request =>
        {
            bool isTags = request.RequestUri!.AbsolutePath.EndsWith("/refs/tags", StringComparison.Ordinal);
            if (isTags)
            {
                tagRequests++;
            }
            else
            {
                downloadRequests++;
            }

            string json = isTags
                ? """{ "values": [ { "name": "myapp-1.0.0", "date": "2026-01-01T00:00:00Z" } ], "next": "https://api.bitbucket.test/next-tags" }"""
                : """{ "values": [ { "name": "myapp-1.0.0.zip", "size": 1 } ], "next": "https://api.bitbucket.test/next-downloads" }""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });

        var options = CreateOptions();
        options.MaxPages = 1;
        var source = CreateSource(options, CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Single(releases);
        Assert.Equal(1, downloadRequests);
        Assert.Equal(1, tagRequests);
    }

    [Fact]
    public async Task GetReleases_NonPositiveMaxPagesRequestsSinglePagePerFeed()
    {
        int downloadRequests = 0;
        int tagRequests = 0;
        var handler = new StubHttpMessageHandler(request =>
        {
            bool isTags = request.RequestUri!.AbsolutePath.EndsWith("/refs/tags", StringComparison.Ordinal);
            if (isTags)
            {
                tagRequests++;
            }
            else
            {
                downloadRequests++;
            }

            string json = isTags
                ? """{ "values": [], "next": "https://api.bitbucket.test/next-tags" }"""
                : """{ "values": [], "next": "https://api.bitbucket.test/next-downloads" }""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });

        var options = CreateOptions();
        options.MaxPages = 0;
        var source = CreateSource(options, CreateClient(handler));

        await source.GetReleasesAsync();

        Assert.Equal(1, downloadRequests);
        Assert.Equal(1, tagRequests);
    }

    [Fact]
    public async Task GetReleases_CrossOriginNextLink_IsNotFollowed()
    {
        int downloadRequests = 0;
        int tagRequests = 0;
        var handler = new StubHttpMessageHandler(request =>
        {
            bool isTags = request.RequestUri!.AbsolutePath.EndsWith("/refs/tags", StringComparison.Ordinal);
            if (isTags)
            {
                tagRequests++;
            }
            else
            {
                downloadRequests++;
            }

            string json = isTags
                ? """{ "values": [ { "name": "myapp-1.0.0", "date": "2026-01-01T00:00:00Z" } ], "next": "https://evil.example.test/next-tags" }"""
                : """{ "values": [], "next": "https://evil.example.test/next-downloads" }""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });

        var source = CreateSource(CreateOptions(), CreateClient(handler));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Single(releases);
        Assert.Equal(1, downloadRequests);
        Assert.Equal(1, tagRequests);
    }

    [Fact]
    public async Task GetReleases_PaginatedRequestError_ThrowsWithStatus()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            bool isTags = request.RequestUri!.AbsolutePath.EndsWith("/refs/tags", StringComparison.Ordinal);
            if (isTags)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{ "values": [] }""", Encoding.UTF8, "application/json"),
                };
            }

            bool isSecondPage = request.RequestUri!.Query.Contains("&page=2", StringComparison.Ordinal);
            if (isSecondPage)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("{\"message\":\"boom\"}", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{ "values": [], "next": "https://api.bitbucket.test/2.0/repositories/ws/repo/downloads?pagelen=100&page=2" }""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });

        var source = CreateSource(CreateOptions(), CreateClient(handler));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("500", exception.Message, StringComparison.Ordinal);
    }
}
