using System.Text.Json;
using AppUp;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.OwnHubMiddleware;

internal sealed class OwnHubApiMiddleware
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    private readonly string _routePrefix;
    private readonly FileSystemReleaseStore _store;
    private readonly ILogger _logger;

    public OwnHubApiMiddleware(string routePrefix, FileSystemReleaseStore store, ILogger? logger = null)
    {
        _routePrefix = NormalizeRoutePrefix(routePrefix);
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = logger ?? NullLogger.Instance;
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        string[] segments = [];
        bool matched;
        try
        {
            matched = TryGetRelativeSegments(context.Request.Path, out segments);
        }
        catch (ArgumentException exception)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, exception.Message).ConfigureAwait(false);
            return;
        }

        if (!matched)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        try
        {
            await HandleAsync(context, segments).ConfigureAwait(false);
        }
        catch (ReleaseNotFoundException exception)
        {
            await WriteErrorAsync(context, StatusCodes.Status404NotFound, exception.Message).ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, exception.Message).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, $"Invalid JSON: {exception.Message}").ConfigureAwait(false);
        }
    }

    internal static string NormalizeRoutePrefix(string? prefix)
    {
        string value = string.IsNullOrWhiteSpace(prefix) ? OwnHubMiddlewareOptions.DefaultRoutePrefix : prefix.Trim();
        if (!value.StartsWith('/'))
        {
            value = "/" + value;
        }

        while (value.Length > 1 && value.EndsWith('/'))
        {
            value = value[..^1];
        }

        if (value == "/")
        {
            throw new ArgumentException("The route prefix must contain at least one path segment.", nameof(prefix));
        }

        if (value.Contains("//", StringComparison.Ordinal)
            || value.IndexOfAny(['?', '#', '\\']) >= 0
            || value.Any(char.IsControl))
        {
            throw new ArgumentException("The route prefix must be a path without query, fragment, backslashes or control characters.", nameof(prefix));
        }

        return value;
    }

    private async Task HandleAsync(HttpContext context, string[] segments)
    {
        HttpRequest request = context.Request;

        if (segments.Length == 1)
        {
            if (IsSegment(segments[0], "latest"))
            {
                if (HttpMethods.IsGet(request.Method))
                {
                    await HandleGetLatestAsync(context).ConfigureAwait(false);
                    return;
                }

                await WriteMethodNotAllowedAsync(context, "GET").ConfigureAwait(false);
                return;
            }

            if (IsSegment(segments[0], "versions"))
            {
                if (HttpMethods.IsGet(request.Method))
                {
                    await HandleListVersionsAsync(context).ConfigureAwait(false);
                    return;
                }

                if (HttpMethods.IsPost(request.Method))
                {
                    await HandleCreateVersionAsync(context).ConfigureAwait(false);
                    return;
                }

                await WriteMethodNotAllowedAsync(context, "GET, POST").ConfigureAwait(false);
                return;
            }
        }
        else if (segments.Length == 2 && IsSegment(segments[0], "versions"))
        {
            string version = FileSystemReleaseStore.CanonicalizeVersion(segments[1]);
            if (HttpMethods.IsGet(request.Method))
            {
                await HandleGetVersionAsync(context, version).ConfigureAwait(false);
                return;
            }

            if (HttpMethods.IsDelete(request.Method))
            {
                await HandleDeleteVersionAsync(context, version).ConfigureAwait(false);
                return;
            }

            await WriteMethodNotAllowedAsync(context, "GET, DELETE").ConfigureAwait(false);
            return;
        }
        else if (segments.Length == 3 && IsSegment(segments[0], "versions") && IsSegment(segments[2], "changelog"))
        {
            string version = FileSystemReleaseStore.CanonicalizeVersion(segments[1]);
            if (HttpMethods.IsGet(request.Method))
            {
                await HandleGetChangelogAsync(context, version).ConfigureAwait(false);
                return;
            }

            await WriteMethodNotAllowedAsync(context, "GET").ConfigureAwait(false);
            return;
        }
        else if (segments.Length == 4 && IsSegment(segments[0], "versions") && IsSegment(segments[2], "assets"))
        {
            string version = FileSystemReleaseStore.CanonicalizeVersion(segments[1]);
            if (HttpMethods.IsPost(request.Method))
            {
                await HandleUploadAssetAsync(context, version, segments[3]).ConfigureAwait(false);
                return;
            }

            await WriteMethodNotAllowedAsync(context, "POST").ConfigureAwait(false);
            return;
        }
        else if (segments.Length == 3 && IsSegment(segments[0], "downloads"))
        {
            string version = FileSystemReleaseStore.CanonicalizeVersion(segments[1]);
            if (HttpMethods.IsGet(request.Method))
            {
                await HandleDownloadAsync(context, version, segments[2]).ConfigureAwait(false);
                return;
            }

            await WriteMethodNotAllowedAsync(context, "GET").ConfigureAwait(false);
            return;
        }

        await WriteErrorAsync(context, StatusCodes.Status404NotFound, "Not found.").ConfigureAwait(false);
    }

    private async Task HandleListVersionsAsync(HttpContext context)
    {
        IReadOnlyList<StoredReleaseMetadata> releases = await _store
            .ListVersionsAsync(context.RequestAborted)
            .ConfigureAwait(false);
        ReleaseResponse[] payload = releases
            .Select(release => ToReleaseResponse(context, release))
            .ToArray();
        await WriteJsonAsync(context, payload, StatusCodes.Status200OK).ConfigureAwait(false);
    }

    private async Task HandleGetVersionAsync(HttpContext context, string version)
    {
        StoredReleaseMetadata? release = await _store
            .GetVersionAsync(version, context.RequestAborted)
            .ConfigureAwait(false);
        if (release is null)
        {
            await WriteErrorAsync(context, StatusCodes.Status404NotFound, $"Version '{version}' was not found.").ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(context, ToReleaseResponse(context, release), StatusCodes.Status200OK).ConfigureAwait(false);
    }

    private async Task HandleGetChangelogAsync(HttpContext context, string version)
    {
        StoredReleaseMetadata? release = await _store
            .GetVersionAsync(version, context.RequestAborted)
            .ConfigureAwait(false);
        if (release is null)
        {
            await WriteErrorAsync(context, StatusCodes.Status404NotFound, $"Version '{version}' was not found.").ConfigureAwait(false);
            return;
        }

        var payload = new ChangelogResponse
        {
            Version = release.Version,
            Changelog = string.IsNullOrWhiteSpace(release.Changelog) ? null : release.Changelog,
        };
        await WriteJsonAsync(context, payload, StatusCodes.Status200OK).ConfigureAwait(false);
    }

    private async Task HandleCreateVersionAsync(HttpContext context)
    {
        using JsonDocument document = await JsonDocument
            .ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted)
            .ConfigureAwait(false);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !TryGetProperty(root, "version", out JsonElement versionElement)
            || versionElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(versionElement.GetString()))
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "The version is required.").ConfigureAwait(false);
            return;
        }

        if (!TryReadOptionalString(root, "name", out string? name, out bool hasName)
            || !TryReadOptionalString(root, "changelog", out string? changelog, out bool hasChangelog))
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "The name and changelog values must be strings or null.").ConfigureAwait(false);
            return;
        }

        bool prerelease = false;
        bool hasPrerelease = false;
        if (TryGetProperty(root, "prerelease", out JsonElement prereleaseElement)
            && prereleaseElement.ValueKind != JsonValueKind.Null)
        {
            if (prereleaseElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "The prerelease value must be a boolean.").ConfigureAwait(false);
                return;
            }

            prerelease = prereleaseElement.GetBoolean();
            hasPrerelease = true;
        }

        DateTimeOffset? publishedAt = null;
        if (TryGetProperty(root, "publishedAt", out JsonElement publishedAtElement)
            && publishedAtElement.ValueKind != JsonValueKind.Null)
        {
            if (publishedAtElement.ValueKind != JsonValueKind.String
                || !publishedAtElement.TryGetDateTimeOffset(out DateTimeOffset parsedPublishedAt))
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "The publishedAt value must be an ISO 8601 timestamp.").ConfigureAwait(false);
                return;
            }

            publishedAt = parsedPublishedAt;
        }

        ReleaseWriteResult result = await _store
            .CreateOrUpdateVersionAsync(
                versionElement.GetString()!,
                new ReleaseMetadataUpdate(name, hasName, changelog, hasChangelog, publishedAt, prerelease, hasPrerelease),
                context.RequestAborted)
            .ConfigureAwait(false);

        _logger.LogInformation(
            "{Action} version {Version} in OwnHub storage.",
            result.Created ? "Created" : "Updated",
            result.Release.Version);
        context.Response.Headers.Location = BuildRoutePath(
            context,
            $"versions/{Uri.EscapeDataString(result.Release.Version)}");
        await WriteJsonAsync(
            context,
            ToReleaseResponse(context, result.Release),
            result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK).ConfigureAwait(false);
    }

    private async Task HandleUploadAssetAsync(HttpContext context, string version, string assetName)
    {
        AssetWriteResult result = await _store
            .SaveAssetAsync(
                version,
                assetName,
                context.Request.Body,
                context.Request.ContentType,
                context.RequestAborted)
            .ConfigureAwait(false);

        _logger.LogInformation(
            "{Action} asset {Asset} ({Size} bytes) for version {Version}.",
            result.Created ? "Uploaded" : "Replaced",
            result.Asset.Name,
            result.Asset.Size,
            version);
        context.Response.Headers.Location = BuildDownloadPath(context, version, result.Asset.Name);
        await WriteJsonAsync(
            context,
            ToAssetResponse(context, version, result.Asset),
            result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK).ConfigureAwait(false);
    }

    private async Task HandleDownloadAsync(HttpContext context, string version, string assetName)
    {
        StoredAssetFile? asset = await _store
            .GetAssetFileAsync(version, assetName, context.RequestAborted)
            .ConfigureAwait(false);
        if (asset is null)
        {
            await WriteErrorAsync(
                context,
                StatusCodes.Status404NotFound,
                $"Asset '{assetName}' for version '{version}' was not found.").ConfigureAwait(false);
            return;
        }

        var fileInfo = new FileInfo(asset.FilePath);
        if (!fileInfo.Exists)
        {
            await WriteErrorAsync(
                context,
                StatusCodes.Status404NotFound,
                $"Asset '{assetName}' for version '{version}' was not found.").ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = string.IsNullOrWhiteSpace(asset.ContentType)
            ? "application/octet-stream"
            : asset.ContentType;
        context.Response.ContentLength = fileInfo.Length;

        await using FileStream stream = new(
            asset.FilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete,
            81920,
            useAsync: true);
        await stream.CopyToAsync(context.Response.Body, context.RequestAborted).ConfigureAwait(false);
    }

    private async Task HandleDeleteVersionAsync(HttpContext context, string version)
    {
        bool deleted = await _store
            .DeleteVersionAsync(version, context.RequestAborted)
            .ConfigureAwait(false);
        if (!deleted)
        {
            await WriteErrorAsync(context, StatusCodes.Status404NotFound, $"Version '{version}' was not found.").ConfigureAwait(false);
            return;
        }

        _logger.LogInformation("Deleted version {Version} from OwnHub storage.", version);
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }

    private async Task HandleGetLatestAsync(HttpContext context)
    {
        IReadOnlyList<StoredReleaseMetadata> releases = await _store
            .ListVersionsAsync(context.RequestAborted)
            .ConfigureAwait(false);
        if (releases.Count == 0)
        {
            await WriteErrorAsync(context, StatusCodes.Status404NotFound, "No releases are available.").ConfigureAwait(false);
            return;
        }

        StoredReleaseMetadata latest = releases[0];
        var manifest = new ReleaseManifest
        {
            Version = latest.Version,
            Name = latest.Name,
            Notes = latest.Changelog,
            PublishedAt = latest.PublishedAt,
            Prerelease = latest.Prerelease,
            Assets = latest.Assets
                .Select(asset => ToManifestAsset(context, latest.Version, asset))
                .ToList(),
            Releases = releases
                .Select(release => new ManifestRelease
                {
                    Version = release.Version,
                    Name = release.Name,
                    Notes = release.Changelog,
                    PublishedAt = release.PublishedAt,
                    Prerelease = release.Prerelease,
                    Assets = release.Assets
                        .Select(asset => ToManifestAsset(context, release.Version, asset))
                        .ToList(),
                })
                .ToList(),
        };

        await WriteJsonAsync(context, manifest, StatusCodes.Status200OK).ConfigureAwait(false);
    }

    private ReleaseResponse ToReleaseResponse(HttpContext context, StoredReleaseMetadata release)
    {
        return new ReleaseResponse
        {
            Version = release.Version,
            Name = release.Name,
            Changelog = release.Changelog,
            PublishedAt = release.PublishedAt,
            Prerelease = release.Prerelease,
            Assets = release.Assets
                .Select(asset => ToAssetResponse(context, release.Version, asset))
                .ToList(),
        };
    }

    private ReleaseAssetResponse ToAssetResponse(HttpContext context, string version, StoredAssetMetadata asset)
    {
        return new ReleaseAssetResponse
        {
            Name = asset.Name,
            Size = asset.Size,
            Sha256 = asset.Sha256,
            ContentType = asset.ContentType,
            Url = BuildDownloadPath(context, version, asset.Name),
        };
    }

    private ManifestAsset ToManifestAsset(HttpContext context, string version, StoredAssetMetadata asset)
    {
        return new ManifestAsset
        {
            Name = asset.Name,
            Url = BuildAbsoluteDownloadUrl(context, version, asset.Name),
            Sha256 = asset.Sha256,
            Size = asset.Size,
            ContentType = asset.ContentType,
        };
    }

    private string BuildRoutePath(HttpContext context, string relativePath)
    {
        string pathBase = context.Request.PathBase.Value?.TrimEnd('/') ?? string.Empty;
        return $"{pathBase}{_routePrefix}/{relativePath}";
    }

    private string BuildDownloadPath(HttpContext context, string version, string assetName)
    {
        return BuildRoutePath(context, $"downloads/{Uri.EscapeDataString(version)}/{Uri.EscapeDataString(assetName)}");
    }

    private string BuildAbsoluteDownloadUrl(HttpContext context, string version, string assetName)
    {
        string relative = BuildDownloadPath(context, version, assetName);
        string scheme = context.Request.Scheme;
        string host = context.Request.Host.Value;
        if (string.IsNullOrWhiteSpace(scheme) || string.IsNullOrWhiteSpace(host))
        {
            return relative;
        }

        return $"{scheme}://{host}{relative}";
    }

    private bool TryGetRelativeSegments(PathString requestPath, out string[] segments)
    {
        string value = requestPath.Value ?? string.Empty;
        if (!value.StartsWith(_routePrefix, StringComparison.OrdinalIgnoreCase))
        {
            segments = [];
            return false;
        }

        if (value.Length > _routePrefix.Length && value[_routePrefix.Length] != '/')
        {
            segments = [];
            return false;
        }

        string remainder = value.Length > _routePrefix.Length
            ? value[(_routePrefix.Length + 1)..]
            : string.Empty;
        if (remainder.Length == 0)
        {
            segments = [];
            return true;
        }

        string[] rawSegments = remainder.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string[] decoded = new string[rawSegments.Length];
        for (int index = 0; index < rawSegments.Length; index++)
        {
            try
            {
                decoded[index] = Uri.UnescapeDataString(rawSegments[index]);
            }
            catch (UriFormatException)
            {
                throw new ArgumentException("The request path contains an invalid escape sequence.", nameof(requestPath));
            }
        }

        segments = decoded;
        return true;
    }

    private static bool IsSegment(string value, string expected)
    {
        return string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
    {
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool TryReadOptionalString(JsonElement root, string name, out string? value, out bool specified)
    {
        value = null;
        specified = false;
        if (!TryGetProperty(root, name, out JsonElement element))
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.Null)
        {
            specified = true;
            return true;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString();
        specified = true;
        return true;
    }

    private static async Task WriteJsonAsync<T>(HttpContext context, T value, int statusCode)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer
            .SerializeAsync(context.Response.Body, value, JsonOptions, context.RequestAborted)
            .ConfigureAwait(false);
    }

    private static Task WriteErrorAsync(HttpContext context, int statusCode, string message)
    {
        return WriteJsonAsync(context, new ErrorResponse { Error = message }, statusCode);
    }

    private static async Task WriteMethodNotAllowedAsync(HttpContext context, string allow)
    {
        context.Response.Headers["Allow"] = allow;
        await WriteErrorAsync(context, StatusCodes.Status405MethodNotAllowed, "Method not allowed.").ConfigureAwait(false);
    }
}

internal sealed class ReleaseResponse
{
    public string Version { get; set; } = string.Empty;

    public string? Name { get; set; }

    public string? Changelog { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public bool Prerelease { get; set; }

    public List<ReleaseAssetResponse> Assets { get; set; } = [];
}

internal sealed class ReleaseAssetResponse
{
    public string Name { get; set; } = string.Empty;

    public long Size { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    public string? ContentType { get; set; }

    public string Url { get; set; } = string.Empty;
}

internal sealed class ChangelogResponse
{
    public string Version { get; set; } = string.Empty;

    public string? Changelog { get; set; }
}

internal sealed class ErrorResponse
{
    public string Error { get; set; } = string.Empty;
}
