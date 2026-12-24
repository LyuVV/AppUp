using System.Net;
using System.Text;
using AppUp.GitVerse;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class GitVerseUpdateSourceTests
{
    private static GitVerseUpdateOptions CreateOptions() => new()
    {
        Owner = "owner",
        Repository = "repo",
        ApiBaseAddress = new Uri("https://api.gitverse.test"),
    };

    private static GitVerseUpdateSource CreateSource(GitVerseUpdateOptions options, HttpClient? httpClient = null)
    {
        return new GitVerseUpdateSource(options, httpClient, NullLogger<GitVerseUpdateSource>.Instance);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler);

    [Fact]
    public async Task GetReleases_ParsesReleasesAssetsAndFiltersDrafts()
    {
        const string json = """
            [
              {
                "id": 1,
                "tag_name": "v2.0.0",
                "name": "Release 2.0.0",
                "body": "Release notes 2.",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-03-01T00:00:00Z",
                "assets": [
                  {
                    "id": 10,
                    "name": "app-2.0.0-win-x64.zip",
                    "size": 123,
                    "browser_download_url": "https://api.gitverse.test/download/app.zip",
                    "url": "https://api.gitverse.test/public/app.zip"
                  }
                ]
              },
              {
                "id": 2,
                "tag_name": "v9.0.0",
                "draft": true,
                "published_at": "2026-04-01T00:00:00Z"
              },
              {
                "id": 3,
                "tag_name": "v1.5.0",
                "body": "Release notes 1.5.",
                "draft": false,
                "prerelease": true,
                "published_at": "2026-02-01T00:00:00Z",
                "assets": [
                  {
                    "name": "app-1.5.0.zip",
                    "size": 50,
                    "url": "https://api.gitverse.test/public/app-1.5.0.zip"
                  }
                ]
              }
            ]
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["v2.0.0", "v1.5.0"], releases.Select(release => release.TagName));
        ReleaseInfo latest = releases[0];
        Assert.Equal("Release 2.0.0", latest.Name);
        Assert.Equal("Release notes 2.", latest.Body);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), latest.PublishedAt);
        ReleaseAsset asset = Assert.Single(latest.Assets);
        Assert.Equal("app-2.0.0-win-x64.zip", asset.Name);
        Assert.Equal(123, asset.Size);
        Assert.Equal("https://api.gitverse.test/download/app.zip", asset.DownloadUrl);
        Assert.True(releases[1].IsPrerelease);
        Assert.Equal("https://api.gitverse.test/public/app-1.5.0.zip", Assert.Single(releases[1].Assets).DownloadUrl);
    }

    [Fact]
    public async Task GetReleases_SendsBearerTokenFromEnvironmentAndApiAcceptHeader()
    {
        Environment.SetEnvironmentVariable("GITVERSE_TOKEN", "secret-token");
        try
        {
            string? capturedAuthorization = null;
            string? capturedAccept = null;
            Uri? capturedUri = null;
            var handler = new StubHttpMessageHandler(request =>
            {
                capturedAuthorization = request.Headers.Authorization?.ToString();
                capturedAccept = request.Headers.Accept.ToString();
                capturedUri = request.RequestUri;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[]", Encoding.UTF8, "application/json"),
                };
            });

            using var httpClient = CreateClient(handler);
            var source = CreateSource(CreateOptions(), httpClient);

            await source.GetReleasesAsync();

            Assert.Equal("Bearer secret-token", capturedAuthorization);
            Assert.Contains("application/vnd.gitverse.object+json", capturedAccept, StringComparison.Ordinal);
            Assert.Contains("/repos/owner/repo/releases?per_page=20", capturedUri!.AbsoluteUri, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITVERSE_TOKEN", null);
        }
    }

    [Fact]
    public async Task ExplicitToken_OverridesEnvironment()
    {
        Environment.SetEnvironmentVariable("GITVERSE_TOKEN", "wrong");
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

            Assert.Equal("Bearer right", capturedAuthorization);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITVERSE_TOKEN", null);
        }
    }

    [Fact]
    public async Task GetReleases_HttpError_ThrowsWithStatus()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"error\":{\"message\":\"Unauthorized\"}}", HttpStatusCode.Unauthorized);
        var source = CreateSource(CreateOptions(), CreateClient(handler));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("401", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "repo")]
    [InlineData("owner", "")]
    public void Constructor_ThrowsWhenOwnerOrRepositoryMissing(string owner, string repository)
    {
        var options = new GitVerseUpdateOptions
        {
            Owner = owner,
            Repository = repository,
        };

        Assert.Throws<ArgumentException>(() => new GitVerseUpdateSource(options));
    }

    [Fact]
    public async Task DownloadAsset_SendsAuthorizationAndWritesContent()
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
        var asset = new ReleaseAsset("app.zip", payload.Length, "https://api.gitverse.test/download/app.zip", "application/zip");
        string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

        DownloadResult result = await source.DownloadAssetAsync(asset, destination);

        Assert.True(result.Succeeded);
        Assert.Equal("Bearer secret-token", capturedAuthorization);
        Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
        File.Delete(destination);
    }

    [Fact]
    public async Task DownloadAsset_HttpError_ReturnsFailedResult()
    {
        var handler = StubHttpMessageHandler.RespondJson("{\"error\":\"denied\"}", HttpStatusCode.Forbidden);
        using var httpClient = CreateClient(handler);
        var source = CreateSource(CreateOptions(), httpClient);
        var asset = new ReleaseAsset("app.zip", 0, "https://api.gitverse.test/download/app.zip", null);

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
}
