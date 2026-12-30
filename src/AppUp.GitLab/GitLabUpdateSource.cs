using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.GitLab;

/// <summary>
/// An update source that lists releases from GitLab Releases
/// and downloads their release asset links.
/// </summary>
public sealed class GitLabUpdateSource : IUpdateSource
{
    internal const string HttpClientName = "AppUp.GitLab";
    internal const string TokenHeaderName = "PRIVATE-TOKEN";

    private const string DefaultApiBaseAddress = "https://gitlab.com/api/v4";
    private const string UserAgentName = "AppUp";
    private const string UserAgentVersion = "1.0";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILogger _logger;
    private readonly GitLabUpdateOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Uri _releasesUrl;
    private readonly string _apiHost;

    /// <summary>
    /// Creates a new GitLab source.
    /// </summary>
    /// <param name="options">The GitLab source options. Must contain a project path or ID.</param>
    /// <param name="httpClient">Optional pre-configured HTTP client.</param>
    /// <param name="logger">Optional logger.</param>
    public GitLabUpdateSource(
        GitLabUpdateOptions options,
        HttpClient? httpClient = null,
        ILogger<GitLabUpdateSource>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.Project))
        {
            throw new ArgumentException("A GitLab project path or ID must be provided.", nameof(options));
        }

        _logger = logger ?? NullLogger<GitLabUpdateSource>.Instance;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? HttpDownloader.CreateDefaultClient(Math.Max(1, options.TimeoutSeconds));
        _releasesUrl = BuildReleasesUrl(options);
        _apiHost = ResolveApiHost(options);
        ApplyDefaultHeaders();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken = default)
    {
        List<GitLabReleaseDto> dtoList = [];
        Uri? nextUrl = _releasesUrl;
        int maxPages = Math.Max(1, _options.MaxPages);
        int pageCount = 0;
        while (nextUrl is not null && pageCount < maxPages)
        {
            pageCount++;
            using var request = new HttpRequestMessage(HttpMethod.Get, nextUrl);
            AddToken(request);

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string body = await HttpDownloader.ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"GitLab Releases request failed with status {(int)response.StatusCode} ({response.ReasonPhrase ?? "unknown"}). {body}");
            }

            nextUrl = HttpDownloader.GetNextPageUrl(response, nextUrl);

            await using Stream stream = await response
                .Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);

            List<GitLabReleaseDto>? pageReleases = await JsonSerializer
                .DeserializeAsync<List<GitLabReleaseDto>>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (pageReleases is not null)
            {
                dtoList.AddRange(pageReleases);
            }
        }

        List<ReleaseInfo> releases = dtoList
            .Where(dto => !dto.UpcomingRelease && !string.IsNullOrWhiteSpace(dto.TagName))
            .OrderByDescending(dto => dto.ReleasedAt ?? dto.CreatedAt)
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
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
            if (Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out Uri? uri)
                && string.Equals(uri.Host, _apiHost, StringComparison.OrdinalIgnoreCase))
            {
                AddToken(request);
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
            ? "GITLAB_TOKEN"
            : _options.TokenEnvironmentVariable;

        return Environment.GetEnvironmentVariable(variable);
    }

    private void AddToken(HttpRequestMessage request)
    {
        string? token = ResolveToken();
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.TryAddWithoutValidation(TokenHeaderName, token);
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

    private static Uri BuildReleasesUrl(GitLabUpdateOptions options)
    {
        string baseAddress = options.ApiBaseAddress is { } custom
            ? custom.ToString().TrimEnd('/')
            : DefaultApiBaseAddress;
        string project = Uri.EscapeDataString(options.Project!);
        return new Uri($"{baseAddress}/projects/{project}/releases?per_page=20", UriKind.Absolute);
    }

    private static string ResolveApiHost(GitLabUpdateOptions options)
    {
        Uri baseAddress = options.ApiBaseAddress ?? new Uri(DefaultApiBaseAddress, UriKind.Absolute);
        return baseAddress.Host;
    }
}
