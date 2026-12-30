using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AppUp;
using AppUp.OwnHub;
using AppUp.OwnHubMiddleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class OwnHubUpdateSourceTests : IDisposable
{
    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), $"appup-ownhub-client-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private string GetTempFilePath(string fileName)
    {
        Directory.CreateDirectory(_tempDirectory);
        return Path.Combine(_tempDirectory, fileName);
    }

    private static OwnHubUpdateSource CreateSource(HttpClient client, string baseUrl = "https://updates.example.test/appup/api")
    {
        return new OwnHubUpdateSource(
            new OwnHubUpdateOptions { BaseUrl = new Uri(baseUrl) },
            client,
            NullLogger<OwnHubUpdateSource>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    [Fact]
    public async Task GetReleasesAsync_MapsVersionsAndResolvesRelativeAssetUrls()
    {
        var handler = new AsyncStubHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://updates.example.test/hub/appup/api/versions", request.RequestUri!.AbsoluteUri);
            return JsonResponse("""
                [
                  {
                    "version": "1.2.0",
                    "name": "MyApp 1.2.0",
                    "changelog": "Notes 1.2.",
                    "publishedAt": "2026-09-01T12:00:00Z",
                    "prerelease": false,
                    "assets": [
                      {
                        "name": "myapp-1.2.0-win-x64.zip",
                        "size": 42,
                        "sha256": "ABCDEF",
                        "contentType": "application/zip",
                        "url": "/hub/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip"
                      },
                      {
                        "name": "notes.txt",
                        "size": 5,
                        "sha256": "123456",
                        "contentType": "text/plain",
                        "url": "downloads/1.2.0/notes.txt"
                      },
                      {
                        "name": "",
                        "size": 1,
                        "contentType": "application/octet-stream",
                        "url": "https://cdn.example.test/file.zip"
                      },
                      {
                        "name": "missing.zip",
                        "size": 1,
                        "url": ""
                      },
                      {
                        "name": "unsupported.zip",
                        "size": 1,
                        "url": "ftp://updates.example.test/unsupported.zip"
                      }
                    ]
                  },
                  {
                    "version": "1.1.0",
                    "name": null,
                    "changelog": null,
                    "publishedAt": null,
                    "prerelease": true,
                    "assets": null
                  },
                  {
                    "version": "1.0.0",
                    "changelog": "   ",
                    "prerelease": false,
                    "assets": []
                  },
                  {
                    "name": "Release without a version"
                  }
                ]
                """);
        });

        using HttpClient client = new(handler);
        using var source = CreateSource(client, "https://updates.example.test/hub/appup/api");

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(3, releases.Count);
        ReleaseInfo first = releases[0];
        Assert.Equal("1.2.0", first.TagName);
        Assert.Equal("MyApp 1.2.0", first.Name);
        Assert.Null(first.HtmlUrl);
        Assert.Equal("Notes 1.2.", first.Body);
        Assert.False(first.IsPrerelease);
        Assert.Equal(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero), first.PublishedAt);
        Assert.Equal(2, first.Assets.Count);

        ReleaseAsset archive = first.Assets[0];
        Assert.Equal("myapp-1.2.0-win-x64.zip", archive.Name);
        Assert.Equal(42, archive.Size);
        Assert.Equal("ABCDEF", archive.Sha256);
        Assert.Equal("application/zip", archive.ContentType);
        Assert.Equal("https://updates.example.test/hub/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip", archive.DownloadUrl);

        Assert.Equal("https://updates.example.test/hub/appup/api/downloads/1.2.0/notes.txt", first.Assets[1].DownloadUrl);
        Assert.DoesNotContain(first.Assets, candidate => candidate.Name == "file.zip");

        ReleaseInfo second = releases[1];
        Assert.Equal("1.1.0", second.TagName);
        Assert.Null(second.Name);
        Assert.Null(second.Body);
        Assert.True(second.IsPrerelease);
        Assert.Null(second.PublishedAt);
        Assert.Empty(second.Assets);

        ReleaseInfo third = releases[2];
        Assert.Equal("1.0.0", third.TagName);
        Assert.Null(third.Body);
        Assert.Empty(third.Assets);
    }

    [Fact]
    public async Task GetLatestReleaseAsync_ReturnsNewestReleaseFromLatestManifest()
    {
        var handler = new AsyncStubHandler(request =>
        {
            Assert.Equal("http://updates.example.test/appup/api/latest", request.RequestUri!.AbsoluteUri);
            return JsonResponse("""
                {
                  "version": "1.2.0",
                  "name": "MyApp 1.2.0",
                  "notes": "Notes 1.2.",
                  "publishedAt": "2026-09-01T12:00:00Z",
                  "prerelease": false,
                  "assets": [
                    {
                      "name": "myapp-1.2.0-win-x64.zip",
                      "url": "http://updates.example.test/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip",
                      "sha256": "ABCDEF",
                      "size": 42,
                      "contentType": "application/zip"
                    }
                  ],
                  "releases": [
                    {
                      "version": "1.2.0",
                      "name": "MyApp 1.2.0",
                      "notes": "Notes 1.2.",
                      "publishedAt": "2026-09-01T12:00:00Z",
                      "prerelease": false,
                      "assets": [
                        {
                          "name": "myapp-1.2.0-win-x64.zip",
                          "url": "http://updates.example.test/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip",
                          "sha256": "ABCDEF",
                          "size": 42,
                          "contentType": "application/zip"
                        }
                      ]
                    },
                    {
                      "version": "1.0.0",
                      "name": "MyApp 1.0.0",
                      "notes": "Notes 1.0.",
                      "publishedAt": "2026-08-01T10:00:00Z",
                      "prerelease": false,
                      "assets": []
                    }
                  ]
                }
                """);
        });

        using HttpClient client = new(handler);
        using var source = CreateSource(client, "http://updates.example.test/appup/api");

        ReleaseInfo latest = await source.GetLatestReleaseAsync();

        Assert.Equal("1.2.0", latest.TagName);
        Assert.Equal("MyApp 1.2.0", latest.Name);
        Assert.Null(latest.HtmlUrl);
        Assert.Equal("Notes 1.2.", latest.Body);
        Assert.False(latest.IsPrerelease);
        Assert.Equal(new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero), latest.PublishedAt);
        ReleaseAsset asset = Assert.Single(latest.Assets);
        Assert.Equal("myapp-1.2.0-win-x64.zip", asset.Name);
        Assert.Equal("http://updates.example.test/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip", asset.DownloadUrl);
        Assert.Equal("ABCDEF", asset.Sha256);
        Assert.Equal(42, asset.Size);
        Assert.Equal("application/zip", asset.ContentType);
    }

    [Fact]
    public async Task GetLatestReleaseAsync_WithoutReleasesArrayUsesTopLevelRelease()
    {
        var handler = new AsyncStubHandler(_ => JsonResponse("""
            {
              "version": "2.0.0",
              "name": "MyApp 2.0.0",
              "notes": "Notes 2.0.",
              "publishedAt": "2026-10-01T12:00:00Z",
              "prerelease": true,
              "assets": [
                {
                  "name": "myapp-2.0.0.zip",
                  "url": "/appup/api/downloads/2.0.0/myapp-2.0.0.zip",
                  "sha256": "FEDCBA",
                  "size": 10,
                  "contentType": "application/zip"
                }
              ]
            }
            """));

        using HttpClient client = new(handler);
        using var source = CreateSource(client);

        ReleaseInfo latest = await source.GetLatestReleaseAsync();

        Assert.Equal("2.0.0", latest.TagName);
        Assert.Equal("Notes 2.0.", latest.Body);
        Assert.True(latest.IsPrerelease);
        ReleaseAsset asset = Assert.Single(latest.Assets);
        Assert.Equal("https://updates.example.test/appup/api/downloads/2.0.0/myapp-2.0.0.zip", asset.DownloadUrl);
    }

    [Fact]
    public async Task GetVersionChangelogAsync_ReturnsOptionalChangelog()
    {
        var handler = new AsyncStubHandler(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            return path switch
            {
                "/appup/api/versions/1.0.0/changelog" => JsonResponse("{\"version\":\"1.0.0\",\"changelog\":\"Notes 1.0.\"}"),
                "/appup/api/versions/1.1.0/changelog" => JsonResponse("{\"version\":\"1.1.0\",\"changelog\":null}"),
                "/appup/api/versions/1.2.0/changelog" => JsonResponse("{\"version\":\"1.2.0\",\"changelog\":\"   \"}"),
                _ => JsonResponse("{\"error\":\"Version not found.\"}", HttpStatusCode.NotFound),
            };
        });

        using HttpClient client = new(handler);
        using var source = CreateSource(client);

        Assert.Equal("Notes 1.0.", await source.GetVersionChangelogAsync("1.0.0"));
        Assert.Null(await source.GetVersionChangelogAsync("1.1.0"));
        Assert.Null(await source.GetVersionChangelogAsync("1.2.0"));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetVersionChangelogAsync("9.9.9"));
        Assert.Contains("404", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Version not found.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DownloadAssetAsync_VerifiesSha256AndSendsCallerAuthorizationHeader()
    {
        byte[] payload = Encoding.UTF8.GetBytes("archive payload");
        string sha256 = Convert.ToHexString(SHA256.HashData(payload));
        var handler = new AsyncStubHandler(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path == "/appup/api/versions")
            {
                return JsonResponse($$$"""
                    [
                      {
                        "version": "1.2.0",
                        "name": "MyApp 1.2.0",
                        "changelog": "Notes 1.2.",
                        "publishedAt": "2026-09-01T12:00:00Z",
                        "prerelease": false,
                        "assets": [
                          {
                            "name": "myapp-1.2.0-win-x64.zip",
                            "size": {{{payload.Length}}},
                            "sha256": "{{{sha256}}}",
                            "contentType": "application/zip",
                            "url": "/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip"
                          }
                        ]
                      }
                    ]
                    """);
            }

            if (path == "/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload),
                };
            }

            return JsonResponse("{\"error\":\"Asset not found.\"}", HttpStatusCode.NotFound);
        });

        using HttpClient client = new(handler);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "caller-token");
        using var source = CreateSource(client);

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();
        ReleaseAsset asset = Assert.Single(Assert.Single(releases).Assets);

        string destination = GetTempFilePath("myapp-1.2.0-win-x64.zip");
        DownloadResult result = await source.DownloadAssetAsync(asset, destination);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
        Assert.Equal(
            [
                "https://updates.example.test/appup/api/versions",
                "https://updates.example.test/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip",
            ],
            handler.RequestedUrls);
        Assert.All(handler.AuthorizationHeaders, header => Assert.Equal("Bearer caller-token", header));
    }

    [Fact]
    public async Task DownloadAssetAsync_CrossOriginUrl_IsRejectedWithoutSendingAuthorization()
    {
        var handler = new AsyncStubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 2, 3]),
        });
        using HttpClient client = new(handler);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "caller-token");
        using var source = CreateSource(client);

        DownloadResult result = await source.DownloadAssetAsync(
            new ReleaseAsset(
                "file.zip",
                3,
                "https://cdn.example.test/file.zip",
                "application/zip"),
            GetTempFilePath("cross-origin.zip"));

        Assert.False(result.Succeeded);
        Assert.Contains("OwnHub origin", result.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.RequestedUrls);
        Assert.Empty(handler.AuthorizationHeaders);
    }

    [Fact]
    public async Task DownloadAssetAsync_ReportsProgress()
    {
        byte[] payload = Encoding.UTF8.GetBytes("archive payload");
        var handler = new AsyncStubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload),
        });
        using HttpClient client = new(handler);
        using var source = CreateSource(client);
        var progress = new RecordingProgress();

        DownloadResult result = await source.DownloadAssetAsync(
            new ReleaseAsset(
                "app.zip",
                payload.Length,
                "https://updates.example.test/appup/api/downloads/1.2.0/app.zip",
                "application/zip"),
            GetTempFilePath("progress.zip"),
            progress);

        Assert.True(result.Succeeded, result.Error);
        Assert.NotEmpty(progress.Values);
        Assert.Equal(1d, progress.Values[^1], precision: 6);
    }

    [Fact]
    public async Task DownloadAssetAsync_ReturnsFailureOnHashMismatchHttpErrorAndMissingUrl()
    {
        byte[] payload = Encoding.UTF8.GetBytes("archive payload");
        var handler = new AsyncStubHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/missing.zip", StringComparison.Ordinal))
            {
                return JsonResponse("{\"error\":\"Asset not found.\"}", HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            };
        });

        using HttpClient client = new(handler);
        using var source = CreateSource(client);

        string mismatchPath = GetTempFilePath("mismatch.zip");
        DownloadResult mismatch = await source.DownloadAssetAsync(
            new ReleaseAsset(
                "app.zip",
                payload.Length,
                "https://updates.example.test/appup/api/downloads/1.2.0/app.zip",
                "application/zip",
                new string('0', 64)),
            mismatchPath);
        Assert.False(mismatch.Succeeded);
        Assert.Contains("SHA-256 mismatch", mismatch.Error ?? string.Empty, StringComparison.Ordinal);
        Assert.False(File.Exists(mismatchPath));

        DownloadResult notFound = await source.DownloadAssetAsync(
            new ReleaseAsset(
                "missing.zip",
                payload.Length,
                "https://updates.example.test/appup/api/downloads/1.2.0/missing.zip",
                "application/zip"),
            GetTempFilePath("missing.zip"));
        Assert.False(notFound.Succeeded);
        Assert.Contains("404", notFound.Error ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("Asset not found.", notFound.Error ?? string.Empty, StringComparison.Ordinal);

        DownloadResult noUrl = await source.DownloadAssetAsync(
            new ReleaseAsset("no-url.zip", 0, null, null),
            GetTempFilePath("no-url.zip"));
        Assert.False(noUrl.Succeeded);
        Assert.Contains("no download URL", noUrl.Error ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "404", "No releases.")]
    [InlineData(HttpStatusCode.InternalServerError, "500", "Server failure.")]
    public async Task GetReleasesAsync_NonSuccessStatusThrowsWithStatusAndBody(
        HttpStatusCode status,
        string expectedStatus,
        string errorText)
    {
        var handler = new AsyncStubHandler(_ =>
            JsonResponse(JsonSerializer.Serialize(new { error = errorText }), status));

        using HttpClient client = new(handler);
        using var source = CreateSource(client);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());
        Assert.Contains(expectedStatus, exception.Message, StringComparison.Ordinal);
        Assert.Contains(errorText, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetLatestReleaseAsync_EmptyStoreThrowsWithStatusAndBody()
    {
        var handler = new AsyncStubHandler(_ =>
            JsonResponse("{\"error\":\"No releases are available.\"}", HttpStatusCode.NotFound));

        using HttpClient client = new(handler);
        using var source = CreateSource(client);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetLatestReleaseAsync());
        Assert.Contains("404", exception.Message, StringComparison.Ordinal);
        Assert.Contains("No releases are available.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetReleasesAsync_TimeoutIsPropagated()
    {
        var handler = new AsyncStubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using HttpClient client = new(handler)
        {
            Timeout = TimeSpan.FromMilliseconds(50),
        };
        using var source = CreateSource(client);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetReleasesAsync());
    }

    [Fact]
    public async Task Cancellation_IsPropagated()
    {
        var handler = new AsyncStubHandler((_, cancellationToken) =>
            Task.FromCanceled<HttpResponseMessage>(cancellationToken));

        using HttpClient client = new(handler);
        using var source = CreateSource(client);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetReleasesAsync(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.DownloadAssetAsync(
            new ReleaseAsset(
                "app.zip",
                1,
                "https://updates.example.test/appup/api/downloads/1.0.0/app.zip",
                "application/zip"),
            GetTempFilePath("cancelled.zip"),
            cancellationToken: cts.Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-url")]
    [InlineData("ftp://updates.example.test/appup/api")]
    [InlineData("https://updates.example.test/appup/api?key=1")]
    public void Constructor_InvalidBaseUrlThrows(string? baseUrl)
    {
        var options = new OwnHubUpdateOptions
        {
            BaseUrl = string.IsNullOrEmpty(baseUrl) ? null : new Uri(baseUrl, UriKind.RelativeOrAbsolute),
        };

        Assert.Throws<ArgumentException>(() => new OwnHubUpdateSource(options));
    }

    [Fact]
    public async Task EndToEnd_OwnHubMiddlewareClientListsVersionsAndDownloadsVerifiedAsset()
    {
        var store = new FileSystemReleaseStore(_tempDirectory);
        await store.CreateOrUpdateVersionAsync(
            "1.0.0",
            "MyApp 1.0.0",
            "Notes 1.0.",
            new DateTimeOffset(2026, 8, 1, 10, 0, 0, TimeSpan.Zero),
            false);
        await store.CreateOrUpdateVersionAsync(
            "1.2.0",
            "MyApp 1.2.0",
            "Notes 1.2.",
            new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            false);
        byte[] payload = Encoding.UTF8.GetBytes("new archive");
        await store.SaveAssetAsync(
            "1.2.0",
            "myapp-1.2.0-win-x64.zip",
            new MemoryStream(payload),
            "application/zip");

        var middleware = new OwnHubApiMiddleware("/appup/api", store);
        using var handler = new MiddlewareHttpMessageHandler(middleware);
        using HttpClient client = new(handler);
        using var source = CreateSource(client, "http://updates.example.test/appup/api");

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["1.2.0", "1.0.0"], releases.Select(release => release.TagName));
        Assert.Equal("Notes 1.0.", releases[1].Body);
        ReleaseAsset asset = Assert.Single(releases[0].Assets);
        Assert.Equal(
            "http://updates.example.test/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip",
            asset.DownloadUrl);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant(),
            asset.Sha256);
        Assert.Equal(payload.Length, asset.Size);
        Assert.Equal("application/zip", asset.ContentType);

        ReleaseInfo latest = await source.GetLatestReleaseAsync();
        Assert.Equal("1.2.0", latest.TagName);
        Assert.Equal("Notes 1.2.", latest.Body);

        string destination = GetTempFilePath("downloaded.zip");
        DownloadResult download = await source.DownloadAssetAsync(asset, destination);
        Assert.True(download.Succeeded, download.Error);
        Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
    }

    [Fact]
    public async Task EndToEnd_ReverseProxyPathBase_ResolvesAndDownloadsAssets()
    {
        var store = new FileSystemReleaseStore(_tempDirectory);
        await store.CreateOrUpdateVersionAsync(
            "1.0.0",
            "MyApp 1.0.0",
            "Notes 1.0.",
            new DateTimeOffset(2026, 8, 1, 10, 0, 0, TimeSpan.Zero),
            false);
        byte[] payload = Encoding.UTF8.GetBytes("path base archive");
        await store.SaveAssetAsync(
            "1.0.0",
            "myapp-1.0.0-win-x64.zip",
            new MemoryStream(payload),
            "application/zip");

        var middleware = new OwnHubApiMiddleware("/appup/api", store);
        using var handler = new MiddlewareHttpMessageHandler(middleware, "/updates");
        using HttpClient client = new(handler);
        using var source = CreateSource(client, "http://updates.example.test/updates/appup/api");

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseAsset asset = Assert.Single(Assert.Single(releases).Assets);
        Assert.Equal(
            "http://updates.example.test/updates/appup/api/downloads/1.0.0/myapp-1.0.0-win-x64.zip",
            asset.DownloadUrl);

        string destination = GetTempFilePath("path-base-downloaded.zip");
        DownloadResult download = await source.DownloadAssetAsync(asset, destination);
        Assert.True(download.Succeeded, download.Error);
        Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
    }

    private sealed class RecordingProgress : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value)
        {
            Values.Add(value);
        }
    }

    private sealed class AsyncStubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public AsyncStubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
            : this((request, _) => Task.FromResult(handler(request)))
        {
        }

        public AsyncStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        public List<string> RequestedUrls { get; } = [];

        public List<string?> AuthorizationHeaders { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestedUrls.Add(request.RequestUri?.AbsoluteUri ?? string.Empty);
            AuthorizationHeaders.Add(request.Headers.Authorization?.ToString());
            return _handler(request, cancellationToken);
        }
    }

    private sealed class MiddlewareHttpMessageHandler : HttpMessageHandler
    {
        private readonly OwnHubApiMiddleware _middleware;
        private readonly string? _pathBase;

        public MiddlewareHttpMessageHandler(OwnHubApiMiddleware middleware, string? pathBase = null)
        {
            _middleware = middleware;
            _pathBase = pathBase;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = request.Method.Method;
            string path = request.RequestUri!.AbsolutePath;
            if (!string.IsNullOrEmpty(_pathBase))
            {
                Assert.StartsWith(_pathBase + "/", path, StringComparison.Ordinal);
                context.Request.PathBase = _pathBase;
                path = path[_pathBase.Length..];
            }
            context.Request.Path = path;
            context.Request.Scheme = request.RequestUri.Scheme;
            context.Request.Host = new HostString(request.RequestUri.Authority);
            context.Request.QueryString = new QueryString(request.RequestUri.Query);
            context.RequestAborted = cancellationToken;
            var responseBody = new MemoryStream();
            context.Response.Body = responseBody;

            await _middleware.InvokeAsync(context, _ => Task.CompletedTask);

            var response = new HttpResponseMessage((HttpStatusCode)context.Response.StatusCode)
            {
                Content = new ByteArrayContent(responseBody.ToArray()),
            };
            if (!string.IsNullOrWhiteSpace(context.Response.ContentType))
            {
                response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(context.Response.ContentType);
            }

            return response;
        }
    }
}
