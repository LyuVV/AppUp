using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.GitHub;

/// <summary>
/// An update source that lists releases from GitHub Releases
/// and downloads their assets.
/// </summary>
public sealed class GitHubUpdateSource : IUpdateSource
{
    internal const string HttpClientName = "AppUp.GitHub";

    private const string DefaultApiBaseAddress = "https://api.github.com";
    private const string UserAgentName = "AppUp";
    private const string UserAgentVersion = "1.0";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILogger _logger;
    private readonly GitHubUpdateOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Uri _releasesUrl;

    /// <summary>
    /// Creates a new GitHub source.
    /// </summary>
    /// <param name="options">The GitHub source options. Must contain a repository owner and name.</param>
    /// <param name="httpClient">Optional pre-configured HTTP client.</param>
    /// <param name="logger">Optional logger.</param>
    public GitHubUpdateSource(
        GitHubUpdateOptions options,
        HttpClient? httpClient = null,
        ILogger<GitHubUpdateSource>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.Owner) || string.IsNullOrWhiteSpace(options.Repository))
        {
            throw new ArgumentException("GitHub owner and repository must be provided.", nameof(options));
        }

        _logger = logger ?? NullLogger<GitHubUpdateSource>.Instance;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? HttpDownloader.CreateDefaultClient(Math.Max(1, options.TimeoutSeconds));
        ApplyDefaultHeaders();
        _releasesUrl = BuildReleasesUrl(options);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken = default)
    {
        List<GitHubReleaseDto> dtoList = [];
        Uri? nextUrl = _releasesUrl;
        int maxPages = Math.Max(1, _options.MaxPages);
        int pageCount = 0;
        while (nextUrl is not null && pageCount < maxPages)
        {
            pageCount++;
            using var request = new HttpRequestMessage(HttpMethod.Get, nextUrl);
            string? token = ResolveToken();
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string body = await HttpDownloader.ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"GitHub Releases request failed with status {(int)response.StatusCode} ({response.ReasonPhrase ?? "unknown"}). {body}");
            }

            nextUrl = HttpDownloader.GetNextPageUrl(response, nextUrl);

            await using Stream stream = await response
                .Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);

            List<GitHubReleaseDto>? pageReleases = await JsonSerializer
                .DeserializeAsync<List<GitHubReleaseDto>>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (pageReleases is not null)
            {
                dtoList.AddRange(pageReleases);
            }
        }

        List<ReleaseInfo> releases = dtoList
            .Where(dto => !dto.Draft && !string.IsNullOrWhiteSpace(dto.TagName))
            .OrderByDescending(dto => dto.PublishedAt)
            .Select(dto => dto.ToModel())
            .ToList();

        _logger.LogDebug(
            "Fetched {Count} releases from {Url} across {Pages} page(s).",
            releases.Count,
            _releasesUrl,
            pageCount);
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
            // GitHub asset downloads are redirected to the CDN; the signed redirect does not
            // need the Authorization header, but the initial request does (private repositories).
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
            string? token = ResolveToken();
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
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

    private string? ResolveToken()
    {
        if (!string.IsNullOrWhiteSpace(_options.Token))
        {
            return _options.Token;
        }

        string variable = string.IsNullOrWhiteSpace(_options.TokenEnvironmentVariable)
            ? "GITHUB_TOKEN"
            : _options.TokenEnvironmentVariable;

        return Environment.GetEnvironmentVariable(variable);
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

    private static Uri BuildReleasesUrl(GitHubUpdateOptions options)
    {
        string baseAddress = options.ApiBaseAddress is { } custom
            ? custom.ToString().TrimEnd('/')
            : DefaultApiBaseAddress;
        string owner = Uri.EscapeDataString(options.Owner!);
        string repository = Uri.EscapeDataString(options.Repository!);
        return new Uri($"{baseAddress}/repos/{owner}/{repository}/releases?per_page=20", UriKind.Absolute);
    }
}
