using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Bitbucket;

/// <summary>
/// An update source for Bitbucket Cloud repositories. Repository tags are exposed as releases,
/// and the repository's downloaded artifacts are exposed as their assets.
/// </summary>
public sealed class BitbucketUpdateSource : IUpdateSource
{
    internal const string HttpClientName = "AppUp.Bitbucket";

    private const string DefaultApiBaseAddress = "https://api.bitbucket.org/2.0";
    private const string UserAgentName = "AppUp";
    private const string UserAgentVersion = "1.0";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILogger _logger;
    private readonly BitbucketUpdateOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _apiBaseAddress;
    private readonly string _tagsUrl;
    private readonly string _downloadsUrl;
    private readonly string _downloadsUrlPrefix;
    private readonly string _apiHost;

    /// <summary>
    /// Creates a new Bitbucket Cloud source.
    /// </summary>
    /// <param name="options">The Bitbucket source options. Must contain a workspace and repository.</param>
    /// <param name="httpClient">Optional pre-configured HTTP client.</param>
    /// <param name="logger">Optional logger.</param>
    public BitbucketUpdateSource(
        BitbucketUpdateOptions options,
        HttpClient? httpClient = null,
        ILogger<BitbucketUpdateSource>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.Workspace) || string.IsNullOrWhiteSpace(options.Repository))
        {
            throw new ArgumentException("Bitbucket workspace and repository must be provided.", nameof(options));
        }

        _logger = logger ?? NullLogger<BitbucketUpdateSource>.Instance;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? HttpDownloader.CreateDefaultClient(Math.Max(1, options.TimeoutSeconds));

        Uri apiBaseAddress = options.ApiBaseAddress ?? new Uri(DefaultApiBaseAddress, UriKind.Absolute);
        _apiBaseAddress = apiBaseAddress.ToString().TrimEnd('/');
        _apiHost = apiBaseAddress.Host;
        string workspace = Uri.EscapeDataString(options.Workspace!);
        string repository = Uri.EscapeDataString(options.Repository!);
        _tagsUrl = $"{_apiBaseAddress}/repositories/{workspace}/{repository}/refs/tags?pagelen=20";
        _downloadsUrlPrefix = $"{_apiBaseAddress}/repositories/{workspace}/{repository}/downloads";
        _downloadsUrl = $"{_downloadsUrlPrefix}?pagelen=100";
        ApplyDefaultHeaders();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken = default)
    {
        List<BitbucketDownloadDto> downloads = await GetValuesAsync<BitbucketDownloadDto>(
            new Uri(_downloadsUrl, UriKind.Absolute),
            "downloads",
            cancellationToken).ConfigureAwait(false);

        IReadOnlyList<ReleaseAsset> assets = downloads
            .Where(download => !string.IsNullOrWhiteSpace(download.Name))
            .Select(download => new ReleaseAsset(
                download.Name!,
                download.Size,
                ResolveDownloadUrl(download),
                null))
            .ToList();

        List<BitbucketTagDto> tags = await GetValuesAsync<BitbucketTagDto>(
            new Uri(_tagsUrl, UriKind.Absolute),
            "tags",
            cancellationToken).ConfigureAwait(false);

        List<ReleaseInfo> releases = tags
            .Where(tag => !string.IsNullOrWhiteSpace(tag.Name))
            .OrderByDescending(tag => tag.Date)
            .Select(tag => tag.ToModel(assets))
            .ToList();

        _logger.LogDebug(
            "Fetched {ReleaseCount} tags and {AssetCount} download(s) from {Url}.",
            releases.Count,
            assets.Count,
            _tagsUrl);
        return releases;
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

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
            if (Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out Uri? uri)
                && string.Equals(uri.Host, _apiHost, StringComparison.OrdinalIgnoreCase))
            {
                AddAuthorization(request);
            }

            return await HttpDownloader
                .DownloadAsync(_httpClient, request, asset.Sha256, destinationPath, progress, cancellationToken)
                .ConfigureAwait(false);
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

    private async Task<List<T>> GetValuesAsync<T>(
        Uri url,
        string resourceName,
        CancellationToken cancellationToken)
    {
        List<T> values = [];
        Uri? nextUrl = url;
        int maxPages = Math.Max(1, _options.MaxPages);
        int pageCount = 0;
        while (nextUrl is not null && pageCount < maxPages)
        {
            pageCount++;
            using var request = new HttpRequestMessage(HttpMethod.Get, nextUrl);
            AddAuthorization(request);

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string body = await HttpDownloader.ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"Bitbucket {resourceName} request failed with status {(int)response.StatusCode} ({response.ReasonPhrase ?? "unknown"}). {body}");
            }

            await using Stream stream = await response
                .Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);

            BitbucketPaginatedDto<T>? page = await JsonSerializer
                .DeserializeAsync<BitbucketPaginatedDto<T>>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (page?.Values is { } pageValues)
            {
                values.AddRange(pageValues);
            }

            nextUrl = ResolveNextPageUrl(page?.Next, nextUrl);
        }

        _logger.LogDebug(
            "Fetched {Count} {Resource} value(s) from {Url} across {Pages} page(s).",
            values.Count,
            resourceName,
            url,
            pageCount);
        return values;
    }

    private static Uri? ResolveNextPageUrl(string? next, Uri currentUrl)
    {
        if (string.IsNullOrWhiteSpace(next))
        {
            return null;
        }

        return Uri.TryCreate(currentUrl, next, out Uri? nextUrl)
            && HttpDownloader.IsSafeNextPageUrl(currentUrl, nextUrl)
            ? nextUrl
            : null;
    }

    private string ResolveDownloadUrl(BitbucketDownloadDto download)
    {
        if (!string.IsNullOrWhiteSpace(download.DownloadUrl))
        {
            return download.DownloadUrl;
        }

        if (!string.IsNullOrWhiteSpace(download.Links?.Self?.Href))
        {
            return download.Links!.Self!.Href!;
        }

        return $"{_downloadsUrlPrefix}/{Uri.EscapeDataString(download.Name!)}";
    }

    private string? ResolveToken()
    {
        if (!string.IsNullOrWhiteSpace(_options.Token))
        {
            return _options.Token;
        }

        string variable = string.IsNullOrWhiteSpace(_options.TokenEnvironmentVariable)
            ? "BITBUCKET_TOKEN"
            : _options.TokenEnvironmentVariable;

        return Environment.GetEnvironmentVariable(variable);
    }

    private void AddAuthorization(HttpRequestMessage request)
    {
        string? token = ResolveToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            string credentials = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{_options.Username}:{token}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        }
        else
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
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
