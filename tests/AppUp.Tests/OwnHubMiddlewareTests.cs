using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AppUp;
using AppUp.OwnHubMiddleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

namespace AppUp.Tests;

public sealed class OwnHubMiddlewareTests : IDisposable
{
    private readonly string _tempDirectory;

    public OwnHubMiddlewareTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"appup-ownhub-tests-{Guid.NewGuid():N}");
    }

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

    private OwnHubApiMiddleware CreateMiddleware(out FileSystemReleaseStore store, string routePrefix = "/appup/api")
    {
        store = new FileSystemReleaseStore(_tempDirectory);
        return new OwnHubApiMiddleware(routePrefix, store);
    }

    private static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static async Task<MiddlewareResponse> InvokeAsync(
        OwnHubApiMiddleware middleware,
        string method,
        string path,
        string? jsonBody = null,
        byte[]? bodyBytes = null,
        string? contentType = null,
        string host = "example.com",
        string scheme = "https",
        string? pathBase = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host);
        if (pathBase is not null)
        {
            context.Request.PathBase = pathBase;
        }
        if (jsonBody is not null)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
            context.Request.Body = new MemoryStream(bytes);
            context.Request.ContentType = contentType ?? "application/json";
        }
        else if (bodyBytes is not null)
        {
            context.Request.Body = new MemoryStream(bodyBytes);
            if (contentType is not null)
            {
                context.Request.ContentType = contentType;
            }
        }

        var responseBody = new MemoryStream();
        context.Response.Body = responseBody;
        bool nextCalled = false;
        RequestDelegate next = _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        };

        await middleware.InvokeAsync(context, next);

        byte[] responseBytes = responseBody.ToArray();
        return new MiddlewareResponse(
            context.Response.StatusCode,
            Encoding.UTF8.GetString(responseBytes),
            responseBytes,
            context.Response.ContentType,
            context.Response.ContentLength,
            context.Response.Headers.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            nextCalled);
    }

    private static async Task<MiddlewareResponse> CreateVersionAsync(
        OwnHubApiMiddleware middleware,
        string version,
        string? name = null,
        string? changelog = null,
        bool prerelease = false)
    {
        string body = JsonSerializer.Serialize(new
        {
            version,
            name,
            changelog,
            publishedAt = "2026-12-01T10:00:00Z",
            prerelease,
        });
        return await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: body);
    }

    private static async Task<MiddlewareResponse> UploadAssetAsync(
        OwnHubApiMiddleware middleware,
        string version,
        string assetName,
        byte[] content,
        string? contentType = "application/zip")
    {
        return await InvokeAsync(
            middleware,
            "POST",
            $"/appup/api/versions/{version}/assets/{assetName}",
            bodyBytes: content,
            contentType: contentType);
    }

    [Fact]
    public async Task Store_CreateAndGetVersion_WritesReleaseJsonAndPreservesAssets()
    {
        var store = new FileSystemReleaseStore(_tempDirectory);
        var publishedAt = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

        ReleaseWriteResult created = await store.CreateOrUpdateVersionAsync(
            "1.2.0", "App 1.2.0", "Notes.", publishedAt, prerelease: false);
        byte[] payload = Encoding.UTF8.GetBytes("payload");
        await store.SaveAssetAsync("1.2.0", "app-1.2.0.zip", new MemoryStream(payload), "application/zip");
        ReleaseWriteResult updated = await store.CreateOrUpdateVersionAsync(
            "1.2.0", "App 1.2.0 renamed", "Updated notes.", null, prerelease: false);

        Assert.True(created.Created);
        Assert.False(updated.Created);
        Assert.Equal(publishedAt, updated.Release.PublishedAt);
        StoredAssetMetadata asset = Assert.Single(updated.Release.Assets);
        Assert.Equal("app-1.2.0.zip", asset.Name);
        Assert.True(File.Exists(Path.Combine(_tempDirectory, "1.2.0", FileSystemReleaseStore.MetadataFileName)));

        StoredReleaseMetadata? loaded = await store.GetVersionAsync("v1.2.0");
        Assert.NotNull(loaded);
        Assert.Equal("1.2.0", loaded!.Version);
        Assert.Equal("App 1.2.0 renamed", loaded.Name);
        Assert.Equal("Updated notes.", loaded.Changelog);
        Assert.Equal(asset.Sha256, Assert.Single(loaded.Assets).Sha256);
        Assert.Null(await store.GetVersionAsync("9.9.9"));
    }

    [Fact]
    public async Task Store_ListVersions_SortsBySemanticVersionAndSkipsInvalidFolders()
    {
        var store = new FileSystemReleaseStore(_tempDirectory);
        await store.CreateOrUpdateVersionAsync("1.9.0", null, null, null, false);
        await store.CreateOrUpdateVersionAsync("1.10.0", null, null, null, false);
        await store.CreateOrUpdateVersionAsync("2.0.0-beta.1", null, null, null, true);
        Directory.CreateDirectory(Path.Combine(_tempDirectory, "not-a-version"));
        Directory.CreateDirectory(Path.Combine(_tempDirectory, "1.0.0"));

        IReadOnlyList<StoredReleaseMetadata> releases = await store.ListVersionsAsync();

        Assert.Equal(["2.0.0-beta.1", "1.10.0", "1.9.0"], releases.Select(release => release.Version));
        Assert.True(releases[0].Prerelease);
    }

    [Fact]
    public async Task Store_SaveAsset_ComputesSha256SizeContentTypeAndReplaces()
    {
        var store = new FileSystemReleaseStore(_tempDirectory);
        await store.CreateOrUpdateVersionAsync("1.2.0", null, null, null, false);
        byte[] first = Encoding.UTF8.GetBytes("first payload");
        byte[] second = Encoding.UTF8.GetBytes("second payload with more bytes");

        AssetWriteResult created = await store.SaveAssetAsync(
            "1.2.0", "app-win-x64.zip", new MemoryStream(first), "application/zip");
        AssetWriteResult replaced = await store.SaveAssetAsync(
            "1.2.0", "app-win-x64.zip", new MemoryStream(second), "application/octet-stream");

        Assert.True(created.Created);
        Assert.Equal(first.Length, created.Asset.Size);
        Assert.Equal(Sha256Hex(first), created.Asset.Sha256);
        Assert.Equal("application/zip", created.Asset.ContentType);
        Assert.False(replaced.Created);
        Assert.Equal(second.Length, replaced.Asset.Size);
        Assert.Equal(Sha256Hex(second), replaced.Asset.Sha256);

        StoredAssetFile? file = await store.GetAssetFileAsync("1.2.0", "app-win-x64.zip");
        Assert.NotNull(file);
        Assert.Equal("application/octet-stream", file!.ContentType);
        Assert.Equal(second, await File.ReadAllBytesAsync(file.FilePath));
    }

    [Fact]
    public async Task Store_RejectsInvalidVersionsAndMissingVersionForAssets()
    {
        var store = new FileSystemReleaseStore(_tempDirectory);

        foreach (string version in new[] { "", "1.2", "../1.2.0", "1.2.0/evil", "not-a-version" })
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => store.CreateOrUpdateVersionAsync(version, null, null, null, false));
            await Assert.ThrowsAsync<ArgumentException>(() => store.GetVersionAsync(version));
        }

        await Assert.ThrowsAsync<ReleaseNotFoundException>(
            () => store.SaveAssetAsync("9.9.9", "app.zip", new MemoryStream([1]), null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../evil.zip")]
    [InlineData("dir/evil.zip")]
    [InlineData("dir\\evil.zip")]
    [InlineData("release.json")]
    [InlineData("RELEASE.JSON")]
    [InlineData("release.json.")]
    [InlineData("release.json .")]
    [InlineData("trailing.zip.")]
    [InlineData("trailing.zip ")]
    [InlineData("CON")]
    [InlineData("con.zip")]
    [InlineData("NUL.txt")]
    [InlineData("COM1")]
    [InlineData("lpt9.log")]
    [InlineData("bad:name.zip")]
    [InlineData("bad?name.zip")]
    [InlineData(" leading.zip")]
    public void Store_RejectsInvalidAssetNames(string? assetName)
    {
        Assert.False(FileSystemReleaseStore.IsValidAssetName(assetName, out string reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
        Assert.Throws<ArgumentException>(() => FileSystemReleaseStore.ValidateAssetName(assetName));
    }

    [Theory]
    [InlineData("app-1.2.0.zip")]
    [InlineData("app-1.2.0-win-x64.tar.gz")]
    [InlineData("my app (1).zip")]
    [InlineData("console.zip")]
    [InlineData("null.txt")]
    [InlineData("com10.zip")]
    public void Store_AcceptsValidAssetNames(string assetName)
    {
        Assert.True(FileSystemReleaseStore.IsValidAssetName(assetName, out _));
    }

    [Fact]
    public async Task Store_ConcurrentMetadataReadsAndAssetUploads_Succeed()
    {
        var store = new FileSystemReleaseStore(_tempDirectory);
        await store.CreateOrUpdateVersionAsync("1.2.0", "App 1.2.0", "Notes.", null, false);
        byte[] payload = Encoding.UTF8.GetBytes("concurrent payload");

        List<Task> tasks = [];
        for (int index = 0; index < 8; index++)
        {
            tasks.Add(Task.Run(async () =>
            {
                for (int iteration = 0; iteration < 5; iteration++)
                {
                    StoredReleaseMetadata? metadata = await store.GetVersionAsync("1.2.0");
                    Assert.NotNull(metadata);
                    await store.ListVersionsAsync();
                }
            }));
            int writerIndex = index;
            tasks.Add(Task.Run(async () =>
            {
                for (int iteration = 0; iteration < 5; iteration++)
                {
                    await store.SaveAssetAsync(
                        "1.2.0",
                        $"app-{writerIndex}.bin",
                        new MemoryStream(payload),
                        "application/octet-stream");
                }
            }));
        }

        await Task.WhenAll(tasks);

        StoredReleaseMetadata? final = await store.GetVersionAsync("1.2.0");
        Assert.NotNull(final);
        Assert.Equal(8, final!.Assets.Count);
        Assert.All(final.Assets, asset =>
        {
            Assert.Equal(payload.Length, asset.Size);
            Assert.Equal(Sha256Hex(payload), asset.Sha256);
        });
    }

    [Fact]
    public async Task Store_DeleteVersion_RemovesFolder()
    {
        var store = new FileSystemReleaseStore(_tempDirectory);
        await store.CreateOrUpdateVersionAsync("1.2.0", null, null, null, false);

        Assert.True(await store.DeleteVersionAsync("1.2.0"));
        Assert.False(await store.DeleteVersionAsync("1.2.0"));
        Assert.False(Directory.Exists(Path.Combine(_tempDirectory, "1.2.0")));
    }

    [Fact]
    public async Task Endpoints_Versions_CreateListGetUpdateAndDelete()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);

        MiddlewareResponse empty = await InvokeAsync(middleware, "GET", "/appup/api/versions");
        Assert.Equal(200, empty.Status);
        Assert.Equal("[]", empty.Body);

        MiddlewareResponse created = await CreateVersionAsync(middleware, "1.0.0", "App 1.0.0", "Initial release.");
        Assert.Equal(201, created.Status);
        Assert.Equal("/appup/api/versions/1.0.0", created.Headers["Location"]);
        Assert.Equal("1.0.0", ReadString(created, "version"));
        Assert.Equal("Initial release.", ReadString(created, "changelog"));
        Assert.Equal("2026-12-01T10:00:00+00:00", ReadString(created, "publishedAt"));

        MiddlewareResponse updated = await CreateVersionAsync(middleware, "1.0.0", "App 1.0.0", "Updated notes.");
        Assert.Equal(200, updated.Status);
        Assert.Equal("Updated notes.", ReadString(updated, "changelog"));

        MiddlewareResponse newer = await CreateVersionAsync(middleware, "1.1.0", "App 1.1.0", "Newer notes.", prerelease: true);
        Assert.Equal(201, newer.Status);

        MiddlewareResponse list = await InvokeAsync(middleware, "GET", "/appup/api/versions");
        Assert.Equal(200, list.Status);
        using (JsonDocument document = JsonDocument.Parse(list.Body))
        {
            Assert.Equal(2, document.RootElement.GetArrayLength());
            Assert.Equal("1.1.0", document.RootElement[0].GetProperty("version").GetString());
            Assert.True(document.RootElement[0].GetProperty("prerelease").GetBoolean());
            Assert.Equal("1.0.0", document.RootElement[1].GetProperty("version").GetString());
            Assert.Equal("Updated notes.", document.RootElement[1].GetProperty("changelog").GetString());
        }

        MiddlewareResponse get = await InvokeAsync(middleware, "GET", "/appup/api/versions/1.0.0");
        Assert.Equal(200, get.Status);
        Assert.Equal("Updated notes.", ReadString(get, "changelog"));

        Assert.Equal(404, (await InvokeAsync(middleware, "GET", "/appup/api/versions/9.9.9")).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "GET", "/appup/api/versions/not-a-version")).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "GET", "/appup/api/versions/%2e%2e")).Status);

        MiddlewareResponse deleted = await InvokeAsync(middleware, "DELETE", "/appup/api/versions/1.0.0");
        Assert.Equal(204, deleted.Status);
        Assert.Empty(deleted.Bytes);
        Assert.Equal(404, (await InvokeAsync(middleware, "DELETE", "/appup/api/versions/1.0.0")).Status);
        Assert.Equal(404, (await InvokeAsync(middleware, "GET", "/appup/api/versions/1.0.0")).Status);
    }

    [Fact]
    public async Task Endpoints_Versions_UpdatePreservesOmittedMetadataFields()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);
        MiddlewareResponse created = await CreateVersionAsync(
            middleware,
            "1.0.0",
            "App 1.0.0",
            "Initial notes.",
            prerelease: true);
        Assert.Equal(201, created.Status);

        MiddlewareResponse partialUpdate = await InvokeAsync(
            middleware,
            "POST",
            "/appup/api/versions",
            jsonBody: "{\"version\":\"1.0.0\",\"changelog\":\"Partial update.\"}");
        Assert.Equal(200, partialUpdate.Status);
        Assert.Equal("App 1.0.0", ReadString(partialUpdate, "name"));
        Assert.Equal("Partial update.", ReadString(partialUpdate, "changelog"));
        Assert.Equal("2026-12-01T10:00:00+00:00", ReadString(partialUpdate, "publishedAt"));
        using (JsonDocument document = JsonDocument.Parse(partialUpdate.Body))
        {
            Assert.True(document.RootElement.GetProperty("prerelease").GetBoolean());
        }

        MiddlewareResponse clearName = await InvokeAsync(
            middleware,
            "POST",
            "/appup/api/versions",
            jsonBody: "{\"version\":\"1.0.0\",\"name\":null}");
        Assert.Equal(200, clearName.Status);
        using (JsonDocument document = JsonDocument.Parse(clearName.Body))
        {
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("name").ValueKind);
            Assert.True(document.RootElement.GetProperty("prerelease").GetBoolean());
        }
        Assert.Equal("Partial update.", ReadString(clearName, "changelog"));
    }

    [Fact]
    public async Task Endpoints_Versions_InvalidRequestsReturnBadRequest()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);

        Assert.Equal(400, (await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: "{not json")).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: "")).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: "null")).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: "{}")).Status);
        Assert.Equal(
            400,
            (await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: "{\"version\":\"invalid\"}")).Status);
        Assert.Equal(
            400,
            (await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: "{\"version\":\"1.0.0\",\"name\":5}")).Status);
        Assert.Equal(
            400,
            (await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: "{\"version\":\"1.0.0\",\"prerelease\":\"yes\"}")).Status);
        Assert.Equal(
            400,
            (await InvokeAsync(middleware, "POST", "/appup/api/versions", jsonBody: "{\"version\":\"1.0.0\",\"publishedAt\":\"not-a-date\"}")).Status);

        MiddlewareResponse methodNotAllowed = await InvokeAsync(middleware, "PUT", "/appup/api/versions");
        Assert.Equal(405, methodNotAllowed.Status);
        Assert.Equal("GET, POST", methodNotAllowed.Headers["Allow"]);
    }

    [Fact]
    public async Task Endpoints_Changelog_ReturnsOptionalChangelogGracefully()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);
        await CreateVersionAsync(middleware, "1.0.0", changelog: "Notes 1.0.");
        await CreateVersionAsync(middleware, "1.1.0", changelog: null);
        await CreateVersionAsync(middleware, "1.2.0", changelog: "   ");

        MiddlewareResponse present = await InvokeAsync(middleware, "GET", "/appup/api/versions/1.0.0/changelog");
        Assert.Equal(200, present.Status);
        Assert.Equal("1.0.0", ReadString(present, "version"));
        Assert.Equal("Notes 1.0.", ReadString(present, "changelog"));

        MiddlewareResponse missing = await InvokeAsync(middleware, "GET", "/appup/api/versions/1.1.0/changelog");
        Assert.Equal(200, missing.Status);
        using (JsonDocument document = JsonDocument.Parse(missing.Body))
        {
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("changelog").ValueKind);
        }

        MiddlewareResponse whitespace = await InvokeAsync(middleware, "GET", "/appup/api/versions/1.2.0/changelog");
        Assert.Equal(200, whitespace.Status);
        using (JsonDocument document = JsonDocument.Parse(whitespace.Body))
        {
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("changelog").ValueKind);
        }

        Assert.Equal(404, (await InvokeAsync(middleware, "GET", "/appup/api/versions/9.9.9/changelog")).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "GET", "/appup/api/versions/nope/changelog")).Status);
        Assert.Equal(405, (await InvokeAsync(middleware, "POST", "/appup/api/versions/1.0.0/changelog")).Status);
    }

    [Fact]
    public async Task Endpoints_Assets_UploadListDownloadAndRejectTraversal()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);
        await CreateVersionAsync(middleware, "1.2.0");
        byte[] payload = Encoding.UTF8.GetBytes("archive bytes");
        string expectedHash = Sha256Hex(payload);

        MiddlewareResponse uploaded = await UploadAssetAsync(
            middleware, "1.2.0", "app-1.2.0-win-x64.zip", payload, "application/zip");
        Assert.Equal(201, uploaded.Status);
        Assert.Equal("/appup/api/downloads/1.2.0/app-1.2.0-win-x64.zip", uploaded.Headers["Location"]);
        Assert.Equal("app-1.2.0-win-x64.zip", ReadString(uploaded, "name"));
        Assert.Equal(payload.Length, ReadInt64(uploaded, "size"));
        Assert.Equal(expectedHash, ReadString(uploaded, "sha256"));
        Assert.Equal("application/zip", ReadString(uploaded, "contentType"));
        Assert.Equal("/appup/api/downloads/1.2.0/app-1.2.0-win-x64.zip", ReadString(uploaded, "url"));

        MiddlewareResponse version = await InvokeAsync(middleware, "GET", "/appup/api/versions/1.2.0");
        using (JsonDocument document = JsonDocument.Parse(version.Body))
        {
            JsonElement asset = Assert.Single(document.RootElement.GetProperty("assets").EnumerateArray().ToArray());
            Assert.Equal(expectedHash, asset.GetProperty("sha256").GetString());
            Assert.Equal(payload.Length, asset.GetProperty("size").GetInt64());
        }

        byte[] second = Encoding.UTF8.GetBytes("replacement archive");
        MiddlewareResponse replaced = await UploadAssetAsync(
            middleware, "1.2.0", "app-1.2.0-win-x64.zip", second, "application/zip");
        Assert.Equal(200, replaced.Status);
        Assert.Equal(Sha256Hex(second), ReadString(replaced, "sha256"));

        MiddlewareResponse download = await InvokeAsync(
            middleware, "GET", "/appup/api/downloads/1.2.0/app-1.2.0-win-x64.zip");
        Assert.Equal(200, download.Status);
        Assert.Equal("application/zip", download.ContentType);
        Assert.Equal(second.Length, download.ContentLength);
        Assert.Equal(second, download.Bytes);

        Assert.Equal(404, (await InvokeAsync(middleware, "POST", "/appup/api/versions/9.9.9/assets/app.zip", bodyBytes: payload)).Status);
        Assert.Equal(404, (await InvokeAsync(middleware, "GET", "/appup/api/downloads/1.2.0/missing.zip")).Status);
        Assert.Equal(404, (await InvokeAsync(middleware, "GET", "/appup/api/downloads/9.9.9/app.zip")).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "POST", "/appup/api/versions/1.2.0/assets/release.json", bodyBytes: payload)).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "POST", "/appup/api/versions/1.2.0/assets/..%2Fevil.zip", bodyBytes: payload)).Status);
        Assert.Equal(400, (await InvokeAsync(middleware, "GET", "/appup/api/downloads/1.2.0/..")).Status);
        Assert.Equal(405, (await InvokeAsync(middleware, "GET", "/appup/api/versions/1.2.0/assets/app.zip")).Status);
    }

    [Fact]
    public async Task Endpoints_DownloadWithoutContentType_UsesOctetStream()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);
        await CreateVersionAsync(middleware, "1.0.0");
        byte[] payload = [1, 2, 3];
        await UploadAssetAsync(middleware, "1.0.0", "app.bin", payload, contentType: null);

        MiddlewareResponse download = await InvokeAsync(middleware, "GET", "/appup/api/downloads/1.0.0/app.bin");

        Assert.Equal(200, download.Status);
        Assert.Equal("application/octet-stream", download.ContentType);
        Assert.Equal(payload, download.Bytes);
    }

    [Fact]
    public async Task Endpoints_Latest_ReturnsManifestCompatibleWithManifestUpdateSource()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);
        await CreateVersionAsync(middleware, "1.0.0", "App 1.0", "Notes 1.0.");
        byte[] oldPayload = Encoding.UTF8.GetBytes("old archive");
        await UploadAssetAsync(middleware, "1.0.0", "app-1.0.0-win-x64.zip", oldPayload);
        await CreateVersionAsync(middleware, "1.2.0", "App 1.2", "Notes 1.2.");
        byte[] newPayload = Encoding.UTF8.GetBytes("new archive");
        await UploadAssetAsync(middleware, "1.2.0", "app-1.2.0-win-x64.zip", newPayload);

        MiddlewareResponse latest = await InvokeAsync(middleware, "GET", "/appup/api/latest", host: "updates.example.test", scheme: "http");
        Assert.Equal(200, latest.Status);
        using (JsonDocument document = JsonDocument.Parse(latest.Body))
        {
            JsonElement root = document.RootElement;
            Assert.Equal("1.2.0", root.GetProperty("version").GetString());
            Assert.Equal("Notes 1.2.", root.GetProperty("notes").GetString());
            Assert.Equal(2, root.GetProperty("releases").GetArrayLength());
            JsonElement asset = root.GetProperty("assets")[0];
            Assert.Equal(
                "http://updates.example.test/appup/api/downloads/1.2.0/app-1.2.0-win-x64.zip",
                asset.GetProperty("url").GetString());
            Assert.Equal(Sha256Hex(newPayload), asset.GetProperty("sha256").GetString());
        }

        using var handler = new MiddlewareHttpMessageHandler(middleware);
        using var httpClient = new HttpClient(handler);
        var source = new ManifestUpdateSource(
            new UpdateSourceOptions
            {
                Kind = "Manifest",
                ManifestUrl = new Uri("http://updates.example.test/appup/api/latest"),
            },
            httpClient);

        IReadOnlyList<ReleaseInfo> releases = await source.GetReleasesAsync();
        Assert.Equal(["1.2.0", "1.0.0"], releases.Select(release => release.TagName));
        Assert.Equal("Notes 1.0.", releases[1].Body);
        ReleaseAsset latestAsset = Assert.Single(releases[0].Assets);
        Assert.Equal("http://updates.example.test/appup/api/downloads/1.2.0/app-1.2.0-win-x64.zip", latestAsset.DownloadUrl);
        Assert.Equal(Sha256Hex(newPayload), latestAsset.Sha256);
        Assert.Equal(newPayload.Length, latestAsset.Size);

        string destination = Path.Combine(Path.GetTempPath(), $"appup-ownhub-download-{Guid.NewGuid():N}.zip");
        try
        {
            DownloadResult download = await source.DownloadAssetAsync(latestAsset, destination);
            Assert.True(download.Succeeded, download.Error);
            Assert.Equal(newPayload, await File.ReadAllBytesAsync(destination));
        }
        finally
        {
            if (File.Exists(destination))
            {
                File.Delete(destination);
            }
        }
    }

    [Fact]
    public async Task Endpoints_Latest_IncludesPathBaseInAbsoluteAssetUrls()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);
        await CreateVersionAsync(middleware, "1.0.0", "App 1.0", "Notes 1.0.");
        await UploadAssetAsync(middleware, "1.0.0", "app-1.0.0-win-x64.zip", [1, 2, 3]);

        MiddlewareResponse latest = await InvokeAsync(
            middleware,
            "GET",
            "/appup/api/latest",
            host: "updates.example.test",
            scheme: "https",
            pathBase: "/updates");

        Assert.Equal(200, latest.Status);
        using JsonDocument document = JsonDocument.Parse(latest.Body);
        Assert.Equal(
            "https://updates.example.test/updates/appup/api/downloads/1.0.0/app-1.0.0-win-x64.zip",
            document.RootElement.GetProperty("assets")[0].GetProperty("url").GetString());
    }

    [Fact]
    public async Task Endpoints_Versions_IncludesPathBaseInRelativeUrlsAndLocations()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);

        MiddlewareResponse created = await InvokeAsync(
            middleware,
            "POST",
            "/appup/api/versions",
            jsonBody: "{\"version\":\"1.0.0\"}",
            pathBase: "/updates");
        Assert.Equal(201, created.Status);
        Assert.Equal("/updates/appup/api/versions/1.0.0", created.Headers["Location"]);

        MiddlewareResponse uploaded = await InvokeAsync(
            middleware,
            "POST",
            "/appup/api/versions/1.0.0/assets/app.zip",
            bodyBytes: [1, 2, 3],
            contentType: "application/zip",
            pathBase: "/updates");
        Assert.Equal(201, uploaded.Status);
        Assert.Equal("/updates/appup/api/downloads/1.0.0/app.zip", uploaded.Headers["Location"]);
        Assert.Equal("/updates/appup/api/downloads/1.0.0/app.zip", ReadString(uploaded, "url"));

        MiddlewareResponse list = await InvokeAsync(
            middleware,
            "GET",
            "/appup/api/versions",
            pathBase: "/updates");
        Assert.Equal(200, list.Status);
        using JsonDocument document = JsonDocument.Parse(list.Body);
        Assert.Equal(
            "/updates/appup/api/downloads/1.0.0/app.zip",
            document.RootElement[0].GetProperty("assets")[0].GetProperty("url").GetString());
    }

    [Fact]
    public async Task Endpoints_Latest_EmptyStoreReturnsNotFound()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);

        MiddlewareResponse response = await InvokeAsync(middleware, "GET", "/appup/api/latest");

        Assert.Equal(404, response.Status);
    }

    [Fact]
    public async Task Middleware_PassesThroughPathsOutsidePrefixAndReturnsNotFoundInside()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _);

        MiddlewareResponse outside = await InvokeAsync(middleware, "GET", "/other/path");
        Assert.True(outside.NextCalled);
        Assert.Equal(200, outside.Status);

        MiddlewareResponse prefixBoundary = await InvokeAsync(middleware, "GET", "/appup/apiversions");
        Assert.True(prefixBoundary.NextCalled);

        MiddlewareResponse inside = await InvokeAsync(middleware, "GET", "/appup/api/unknown");
        Assert.False(inside.NextCalled);
        Assert.Equal(404, inside.Status);
    }

    [Fact]
    public async Task Middleware_CustomRoutePrefixIsUsedInEndpointsAndUrls()
    {
        OwnHubApiMiddleware middleware = CreateMiddleware(out _, "/custom/update");
        await InvokeAsync(
            middleware,
            "POST",
            "/custom/update/versions",
            jsonBody: "{\"version\":\"1.0.0\",\"changelog\":\"Notes.\"}");
        MiddlewareResponse upload = await InvokeAsync(
            middleware,
            "POST",
            "/custom/update/versions/1.0.0/assets/app.zip",
            bodyBytes: [1, 2, 3],
            contentType: "application/zip");

        Assert.Equal(201, upload.Status);
        Assert.Equal("/custom/update/downloads/1.0.0/app.zip", ReadString(upload, "url"));

        MiddlewareResponse latest = await InvokeAsync(middleware, "GET", "/custom/update/latest");
        Assert.Equal(200, latest.Status);
        using JsonDocument document = JsonDocument.Parse(latest.Body);
        Assert.Equal(
            "https://example.com/custom/update/downloads/1.0.0/app.zip",
            document.RootElement.GetProperty("assets")[0].GetProperty("url").GetString());

        Assert.True((await InvokeAsync(middleware, "GET", "/appup/api/versions")).NextCalled);
    }

    [Fact]
    public void DependencyInjection_BindsOptionsFromConfigurationAndCode()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OwnHubMiddleware:RoutePrefix"] = "/configured",
                ["OwnHubMiddleware:StoragePath"] = "configured-releases",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddAppUpOwnHubMiddleware(configuration);
        using (ServiceProvider provider = services.BuildServiceProvider())
        {
            OwnHubMiddlewareOptions options = provider.GetRequiredService<IOptions<OwnHubMiddlewareOptions>>().Value;
            Assert.Equal("/configured", options.RoutePrefix);
            Assert.Equal("configured-releases", options.StoragePath);
        }

        var codeServices = new ServiceCollection();
        codeServices.AddAppUpOwnHubMiddleware(options =>
        {
            options.RoutePrefix = "/code";
            options.StoragePath = _tempDirectory;
        });
        using (ServiceProvider provider = codeServices.BuildServiceProvider())
        {
            OwnHubMiddlewareOptions options = provider.GetRequiredService<IOptions<OwnHubMiddlewareOptions>>().Value;
            Assert.Equal("/code", options.RoutePrefix);
            Assert.Equal(_tempDirectory, options.StoragePath);
        }
    }

    [Fact]
    public async Task UseAppUpOwnHubMiddleware_ServesRequestsFromPipeline()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAppUpOwnHubMiddleware(options =>
        {
            options.RoutePrefix = "/appup/api";
            options.StoragePath = _tempDirectory;
        });
        using ServiceProvider provider = services.BuildServiceProvider();
        var app = new ApplicationBuilder(provider);
        app.UseAppUpOwnHubMiddleware();
        RequestDelegate pipeline = app.Build();

        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/appup/api/versions";
        var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        await pipeline(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("[]", Encoding.UTF8.GetString(responseBody.ToArray()));
    }

    [Fact]
    public void ResolveStoragePath_ResolvesRelativePathAgainstContentRoot()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment
        {
            ContentRootPath = _tempDirectory,
        });
        using ServiceProvider provider = services.BuildServiceProvider();

        string resolved = OwnHubApplicationBuilderExtensions.ResolveStoragePath("releases", provider);

        Assert.Equal(Path.GetFullPath(Path.Combine(_tempDirectory, "releases")), resolved);
    }

    [Fact]
    public void ResolveStoragePath_UsesAbsolutePathUnchanged()
    {
        string absolute = Path.GetFullPath(Path.Combine(_tempDirectory, "absolute-releases"));
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment
        {
            ContentRootPath = Path.Combine(_tempDirectory, "other"),
        });
        using ServiceProvider provider = services.BuildServiceProvider();

        string resolved = OwnHubApplicationBuilderExtensions.ResolveStoragePath(absolute, provider);

        Assert.Equal(absolute, resolved);
    }

    [Fact]
    public void UseAppUpOwnHubMiddleware_MissingStoragePathThrows()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAppUpOwnHubMiddleware(options =>
        {
            options.StoragePath = " ";
        });
        using ServiceProvider provider = services.BuildServiceProvider();
        var app = new ApplicationBuilder(provider);

        Assert.Throws<InvalidOperationException>(() => app.UseAppUpOwnHubMiddleware());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData("/api?x=1")]
    [InlineData("/api#frag")]
    [InlineData("/api\\bad")]
    public void NormalizeRoutePrefix_RejectsInvalidValues(string prefix)
    {
        Assert.Throws<ArgumentException>(() => OwnHubApiMiddleware.NormalizeRoutePrefix(prefix));
    }

    [Theory]
    [InlineData(null, "/appup/api")]
    [InlineData("", "/appup/api")]
    [InlineData("appup/api/", "/appup/api")]
    [InlineData("/custom", "/custom")]
    public void NormalizeRoutePrefix_NormalizesValidValues(string? prefix, string expected)
    {
        Assert.Equal(expected, OwnHubApiMiddleware.NormalizeRoutePrefix(prefix));
    }

    private static string ReadString(MiddlewareResponse response, string propertyName)
    {
        using JsonDocument document = JsonDocument.Parse(response.Body);
        return document.RootElement.GetProperty(propertyName).GetString()!;
    }

    private static long ReadInt64(MiddlewareResponse response, string propertyName)
    {
        using JsonDocument document = JsonDocument.Parse(response.Body);
        return document.RootElement.GetProperty(propertyName).GetInt64();
    }

    private sealed record MiddlewareResponse(
        int Status,
        string Body,
        byte[] Bytes,
        string? ContentType,
        long? ContentLength,
        Dictionary<string, string> Headers,
        bool NextCalled);

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "AppUp.Tests";

        public string EnvironmentName { get; set; } = "Development";

        public string WebRootPath { get; set; } = string.Empty;

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class MiddlewareHttpMessageHandler : HttpMessageHandler
    {
        private readonly OwnHubApiMiddleware _middleware;

        public MiddlewareHttpMessageHandler(OwnHubApiMiddleware middleware)
        {
            _middleware = middleware;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = request.Method.Method;
            context.Request.Path = request.RequestUri!.AbsolutePath;
            context.Request.Scheme = request.RequestUri.Scheme;
            context.Request.Host = new HostString(request.RequestUri.Authority);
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
