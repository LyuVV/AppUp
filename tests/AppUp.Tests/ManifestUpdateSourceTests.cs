using System.Net;
using System.Security.Cryptography;
using System.Text;
using AppUp;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class ManifestUpdateSourceTests
{
    private static string BuildManifestJson(string? version = "1.2.0", string? assetSha = null, string? assetUrl = "https://example.com/app-1.2.0.zip") => $$"""
        {
          "version": "{{version}}",
          "name": "App {{version}}",
          "notes": "Release notes.",
          "publishedAt": "2026-09-01T12:00:00Z",
          "prerelease": false,
          "assets": [
            {
              "name": "app-1.2.0.zip",
              "url": "{{assetUrl}}",
              "sha256": "{{assetSha}}",
              "size": 42,
              "contentType": "application/zip"
            }
          ]
        }
        """;

    private static ManifestUpdateSource CreateSource(UpdateSourceOptions options, HttpClient? httpClient = null)
    {
        return new ManifestUpdateSource(options, httpClient, NullLogger<ManifestUpdateSource>.Instance);
    }

    private static UpdateSourceOptions CreateOptions() => new()
    {
        Kind = UpdateSourceKind.Manifest,
        ManifestUrl = new Uri("https://example.com/update.json"),
    };

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler);

    private static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    [Fact]
    public async Task GetReleases_ParsesManifest()
    {
        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(BuildManifestJson(assetUrl: "https://example.com/dl.zip", assetSha: "abc"))));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseInfo release = Assert.Single(releases);
        Assert.Equal("1.2.0", release.TagName);
        Assert.Equal("Release notes.", release.Body);
        ReleaseAsset asset = Assert.Single(release.Assets);
        Assert.Equal("app-1.2.0.zip", asset.Name);
        Assert.Equal("abc", asset.Sha256);
        Assert.Equal(42, asset.Size);
    }

    [Fact]
    public async Task GetReleases_MissingVersion_Throws()
    {
        var source = CreateSource(
            CreateOptions(),
            CreateClient(StubHttpMessageHandler.RespondJson(BuildManifestJson(version: null))));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("version", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetReleases_HttpError_Throws()
    {
        var source = CreateSource(
            CreateOptions(),
            CreateClient(StubHttpMessageHandler.RespondJson("{\"message\":\"gone\"}", HttpStatusCode.NotFound)));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("404", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetReleases_AssetWithoutUrl_IsOmitted()
    {
        const string json = """
            {
              "version": "1.2.0",
              "assets": [
                { "name": "without-url.zip" },
                { "name": "with-url.zip", "url": "https://example.com/with-url.zip" }
              ]
            }
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        string[] assetNames = Assert.Single(releases).Assets.Select(asset => asset.Name).ToArray();
        Assert.Equal(["with-url.zip"], assetNames);
    }

    [Fact]
    public async Task GetReleases_AssetNameDefaultsToUrlFileName()
    {
        const string json = """
            {
              "version": "1.2.0",
              "assets": [ { "url": "https://example.com/folder/app-1.2.0.zip?x=1" } ]
            }
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal("app-1.2.0.zip", Assert.Single(Assert.Single(releases).Assets).Name);
    }

    [Fact]
    public async Task DownloadAsset_MatchingHash_Succeeds()
    {
        byte[] payload = Encoding.UTF8.GetBytes("hello world");
        var source = CreateSource(
            CreateOptions(),
            CreateClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            })));
        var asset = new ReleaseAsset("app.zip", payload.Length, "https://example.com/app.zip", "application/zip", Sha256Hex(payload));
        string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

        DownloadResult result = await source.DownloadAssetAsync(asset, destination);

        Assert.True(result.Succeeded);
        Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
        File.Delete(destination);
    }

    [Fact]
    public async Task DownloadAsset_MismatchedHash_FailsAndDeletesFile()
    {
        byte[] payload = Encoding.UTF8.GetBytes("hello world");
        var source = CreateSource(
            CreateOptions(),
            CreateClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            })));
        var asset = new ReleaseAsset("app.zip", payload.Length, "https://example.com/app.zip", "application/zip", new string('0', 64));
        string destination = Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.zip");

        DownloadResult result = await source.DownloadAssetAsync(asset, destination);

        Assert.False(result.Succeeded);
        Assert.Contains("SHA-256 mismatch", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task DownloadAsset_HttpError_ReturnsFailedResult()
    {
        var source = CreateSource(
            CreateOptions(),
            CreateClient(StubHttpMessageHandler.RespondJson("{\"message\":\"gone\"}", HttpStatusCode.NotFound)));
        var asset = new ReleaseAsset("app.zip", 0, "https://example.com/app.zip", "application/zip");

        DownloadResult result = await source.DownloadAssetAsync(asset, "unused.zip");

        Assert.False(result.Succeeded);
        Assert.Contains("404", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DownloadAsset_WithoutUrl_ReturnsFailedResult()
    {
        var source = CreateSource(CreateOptions(), CreateClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))));
        var asset = new ReleaseAsset("app.zip", 0, null, null);

        DownloadResult result = await source.DownloadAssetAsync(asset, "unused.zip");

        Assert.False(result.Succeeded);
        Assert.Contains("no download URL", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetReleases_MultiVersionManifest_ParsesAllReleases()
    {
        const string json = """
            {
              "releases": [
                {
                  "version": "1.3.0",
                  "name": "App 1.3.0",
                  "notes": "Notes 1.3.",
                  "prerelease": false,
                  "publishedAt": "2026-09-03T12:00:00Z",
                  "assets": [
                    {
                      "name": "app-1.3.0.zip",
                      "url": "https://example.com/app-1.3.0.zip",
                      "size": 30
                    }
                  ]
                },
                {
                  "version": "1.2.0",
                  "name": "App 1.2.0",
                  "notes": "Notes 1.2.",
                  "prerelease": false,
                  "publishedAt": "2026-09-02T12:00:00Z",
                  "assets": [
                    {
                      "url": "https://example.com/app-1.2.0.zip"
                    }
                  ]
                },
                {
                  "version": "1.1.0-rc.1",
                  "notes": "Notes 1.1 RC.",
                  "prerelease": true
                }
              ]
            }
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        Assert.Equal(["1.3.0", "1.2.0", "1.1.0-rc.1"], releases.Select(release => release.TagName));
        ReleaseInfo first = releases[0];
        Assert.Equal("App 1.3.0", first.Name);
        Assert.Equal("Notes 1.3.", first.Body);
        Assert.Equal("https://example.com/update.json", first.HtmlUrl);
        Assert.Equal(new DateTimeOffset(2026, 9, 3, 12, 0, 0, TimeSpan.Zero), first.PublishedAt);
        Assert.Equal("app-1.3.0.zip", Assert.Single(first.Assets).Name);
        Assert.Equal("app-1.2.0.zip", Assert.Single(releases[1].Assets).Name);
        Assert.True(releases[2].IsPrerelease);
        Assert.Empty(releases[2].Assets);
    }

    [Fact]
    public async Task GetReleases_MultiVersionManifestWithoutReleaseVersion_Throws()
    {
        const string json = """
            {
              "releases": [
                { "version": "1.2.0", "notes": "Valid." },
                { "notes": "Missing version." }
              ]
            }
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.GetReleasesAsync());

        Assert.Contains("without a version", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetReleases_MultiVersionManifestWithoutAnyVersion_Throws()
    {
        const string json = """{ "releases": [ { "notes": "Missing version." } ] }""";

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => source.GetReleasesAsync());
    }

    [Fact]
    public async Task GetReleases_EmptyReleasesArray_FallsBackToTopLevelRelease()
    {
        const string json = """
            {
              "version": "1.2.0",
              "notes": "Top-level notes.",
              "releases": []
            }
            """;

        var source = CreateSource(CreateOptions(), CreateClient(StubHttpMessageHandler.RespondJson(json)));

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();

        ReleaseInfo release = Assert.Single(releases);
        Assert.Equal("1.2.0", release.TagName);
        Assert.Equal("Top-level notes.", release.Body);
    }
}