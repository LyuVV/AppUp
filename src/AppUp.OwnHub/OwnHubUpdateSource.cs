using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.OwnHub;

/// <summary>
/// An update source that reads releases from the OwnHub middleware REST API
/// and downloads their assets.
/// </summary>
public sealed class OwnHubUpdateSource : IUpdateSource
{
    /// <summary>The name of the HTTP client registered by <c>AddAppUpOwnHub</c>.</summary>
    public const string HttpClientName = "AppUp.OwnHub";

    private const string UserAgentName = "AppUp";
    private const string UserAgentVersion = "1.0";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILogger _logger;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Uri _baseUri;
    private readonly Uri _versionsUrl;
    private readonly Uri _latestUrl;

    /// <summary>
    /// Creates a new OwnHub source.
    /// </summary>
    /// <param name="options">The OwnHub source options. Must contain a base URL.</param>
    /// <param name="httpClient">Optional pre-configured HTTP client. The source does not dispose it.</param>
    /// <param name="logger">Optional logger.</param>
    public OwnHubUpdateSource(
        OwnHubUpdateOptions options,
        HttpClient? httpClient = null,
        ILogger<OwnHubUpdateSource>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _baseUri = NormalizeBaseUrl(options);
        _logger = logger ?? NullLogger<OwnHubUpdateSource>.Instance;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? HttpDownloader.CreateDefaultClient(Math.Max(1, options.TimeoutSeconds));
        ApplyDefaultHeaders();
        _versionsUrl = new Uri(_baseUri, "versions");
        _latestUrl = new Uri(_baseUri, "latest");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken = default)
    {
        List<OwnHubReleaseDto>? dtoList = await GetJsonAsync<List<OwnHubReleaseDto>>(
            _versionsUrl,
            "OwnHub versions",
            cancellationToken).ConfigureAwait(false);

        List<ReleaseInfo> releases = [];
        foreach (OwnHubReleaseDto? dto in dtoList ?? [])
        {
            if (dto is null || string.IsNullOrWhiteSpace(dto.Version))
            {
                continue;
            }

            releases.Add(new ReleaseInfo(
                dto.Version,
                dto.Name,
                null,
                string.IsNullOrWhiteSpace(dto.Changelog) ? null : dto.Changelog,
                dto.Prerelease,
                dto.PublishedAt,
                MapAssets(dto.Assets)));
        }

        _logger.LogDebug("Fetched {Count} release(s) from OwnHub {Url}.", releases.Count, _baseUri);
        return releases;
    }

    /// <summary>
    /// Returns the latest release published by the OwnHub middleware using the <c>/latest</c> endpoint.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<ReleaseInfo> GetLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        ReleaseManifest? manifest = await GetJsonAsync<ReleaseManifest>(
            _latestUrl,
            "OwnHub latest release",
            cancellationToken).ConfigureAwait(false);

        if (manifest is null)
        {
            throw new InvalidOperationException("The OwnHub latest release response is empty.");
        }

        IReadOnlyList<ReleaseInfo> releases = manifest.ToModels(_baseUri);
        ReleaseInfo latest = releases[0] with
        {
            HtmlUrl = null,
            Assets = ResolveAssets(releases[0].Assets),
        };

        _logger.LogDebug("Fetched latest release {Version} from OwnHub {Url}.", latest.TagName, _latestUrl);
        return latest;
    }

    /// <summary>
    /// Returns the changelog of a single version using the <c>/versions/{version}/changelog</c> endpoint.
    /// Returns <see langword="null"/> when the version exists without a changelog.
    /// </summary>
    /// <param name="version">The version to query, for example <c>1.2.0</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<string?> GetVersionChangelogAsync(string version, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        Uri url = new(_baseUri, $"versions/{Uri.EscapeDataString(version)}/changelog");
        OwnHubChangelogDto? payload = await GetJsonAsync<OwnHubChangelogDto>(
            url,
            "OwnHub changelog",
            cancellationToken).ConfigureAwait(false);

        return string.IsNullOrWhiteSpace(payload?.Changelog) ? null : payload.Changelog;
    }

    /// <inheritdoc />
    public async Task<DownloadResult> DownloadAssetAsync(
        ReleaseAsset asset,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (string.IsNullOrWhiteSpace(asset.DownloadUrl))
        {
            return DownloadResult.Failed($"Asset '{asset.Name}' has no download URL.");
        }

        if (!Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out Uri? downloadUri)
            || !IsAllowedOwnHubUrl(downloadUri))
        {
            return DownloadResult.Failed(
                $"Asset '{asset.Name}' download URL must be an absolute HTTP(S) URL on the OwnHub origin '{_baseUri.GetLeftPart(UriPartial.Authority)}'.");
        }

        try
        {
            DownloadResult result = await HttpDownloader
                .DownloadAsync(_httpClient, asset.DownloadUrl, asset.Sha256, destinationPath, progress, cancellationToken)
                .ConfigureAwait(false);

            if (!result.Succeeded)
            {
                _logger.LogError("Asset download failed: {Asset}: {Error}", asset.Name, result.Error);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Asset download failed: {Asset}", asset.Name);
            return DownloadResult.Failed(exception.Message);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private async Task<T?> GetJsonAsync<T>(Uri url, string resourceName, CancellationToken cancellationToken)
        where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using HttpResponseMessage response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string body = await HttpDownloader.ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(
                $"{resourceName} request failed with status {(int)response.StatusCode} ({response.ReasonPhrase ?? "unknown"}). {body}");
        }

        await using Stream stream = await response
            .Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);

        return await JsonSerializer
            .DeserializeAsync<T>(stream, JsonOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    private IReadOnlyList<ReleaseAsset> MapAssets(List<OwnHubAssetDto>? assets)
    {
        if (assets is null)
        {
            return [];
        }

        List<ReleaseAsset> mapped = [];
        foreach (OwnHubAssetDto? asset in assets)
        {
            if (asset is null)
            {
                continue;
            }

            string? downloadUrl = ResolveAssetUrl(asset.Url);
            if (downloadUrl is null)
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(asset.Name) ? DeriveAssetName(downloadUrl) : asset.Name;
            mapped.Add(new ReleaseAsset(name, asset.Size, downloadUrl, asset.ContentType, asset.Sha256));
        }

        return mapped;
    }

    private IReadOnlyList<ReleaseAsset> ResolveAssets(IReadOnlyList<ReleaseAsset> assets)
    {
        List<ReleaseAsset> resolvedAssets = [];
        foreach (ReleaseAsset asset in assets)
        {
            string? downloadUrl = ResolveAssetUrl(asset.DownloadUrl);
            if (downloadUrl is null)
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(asset.Name) ? DeriveAssetName(downloadUrl) : asset.Name;
            resolvedAssets.Add(asset with { Name = name, DownloadUrl = downloadUrl });
        }

        return resolvedAssets;
    }

    private string? ResolveAssetUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        Uri? candidate;
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? absolute))
        {
            candidate = absolute;
        }
        else if (!Uri.TryCreate(_baseUri, url, out candidate))
        {
            return null;
        }

        if (candidate is null || !IsAllowedOwnHubUrl(candidate))
        {
            return null;
        }

        return candidate.AbsoluteUri;
    }

    private bool IsAllowedOwnHubUrl(Uri candidate)
    {
        if (!candidate.IsAbsoluteUri)
        {
            return false;
        }

        if (!string.Equals(candidate.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(candidate.Scheme, _baseUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(candidate.Host, _baseUri.Host, StringComparison.OrdinalIgnoreCase)
            && candidate.Port == _baseUri.Port;
    }

    private static string DeriveAssetName(string url)
    {
        var uri = new Uri(url, UriKind.Absolute);
        string fileName = Path.GetFileName(uri.LocalPath);
        return string.IsNullOrWhiteSpace(fileName) ? "update" : fileName;
    }

    private static Uri NormalizeBaseUrl(OwnHubUpdateOptions options)
    {
        Uri? baseUrl = options.BaseUrl;
        if (baseUrl is null)
        {
            throw new ArgumentException("An OwnHub base URL must be provided.", nameof(options));
        }

        if (!baseUrl.IsAbsoluteUri
            || (!string.Equals(baseUrl.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(baseUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("The OwnHub base URL must be an absolute HTTP or HTTPS URL.", nameof(options));
        }

        if (!string.IsNullOrEmpty(baseUrl.Query) || !string.IsNullOrEmpty(baseUrl.Fragment))
        {
            throw new ArgumentException(
                "The OwnHub base URL must not contain a query string or fragment.",
                nameof(options));
        }

        string text = baseUrl.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/";
        return new Uri(text);
    }

    private void ApplyDefaultHeaders()
    {
        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
        {
            _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(UserAgentName, UserAgentVersion));
        }

        if (!_httpClient.DefaultRequestHeaders.Accept.Any(header => header.MediaType == "application/json"))
        {
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }
    }
}
