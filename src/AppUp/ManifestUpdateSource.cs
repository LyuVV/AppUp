using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp;

/// <summary>
/// A <see cref="UpdateSourceKind.Manifest"/> source that loads a version manifest
/// from a plain HTTP(S) URL and downloads the assets it declares.
/// </summary>
public sealed class ManifestUpdateSource : IUpdateSource
{
    private readonly ILogger _logger;
    private readonly UpdateSourceOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Uri _manifestUrl;

    /// <summary>
    /// Creates a new manifest source.
    /// </summary>
    /// <param name="options">The source options. Must contain a manifest URL.</param>
    /// <param name="httpClient">Optional pre-configured HTTP client.</param>
    /// <param name="logger">Optional logger.</param>
    public ManifestUpdateSource(
        UpdateSourceOptions options,
        HttpClient? httpClient = null,
        ILogger<ManifestUpdateSource>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _manifestUrl = options.ManifestUrl
            ?? throw new ArgumentException("A manifest URL must be provided.", nameof(options));

        _logger = logger ?? NullLogger<ManifestUpdateSource>.Instance;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? CreateDefaultClient(options);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _manifestUrl);
        using HttpResponseMessage response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string body = await HttpDownloader.ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(
                $"Manifest request failed with status {(int)response.StatusCode} ({response.ReasonPhrase ?? "unknown"}). {body}");
        }

        string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        ReleaseManifest? manifest = JsonSerializer.Deserialize<ReleaseManifest>(json);

        if (manifest is null)
        {
            throw new InvalidOperationException("The manifest does not declare a version.");
        }

        IReadOnlyList<ReleaseInfo> releases = manifest.ToModels(_manifestUrl);
        _logger.LogDebug("Loaded {Count} release(s) from manifest {Url}.", releases.Count, _manifestUrl);
        return releases;
    }

    /// <inheritdoc />
    public async Task<DownloadResult> DownloadAssetAsync(
        ReleaseAsset asset,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(asset.DownloadUrl))
        {
            return DownloadResult.Failed($"Asset '{asset.Name}' has no download URL.");
        }

        try
        {
            DownloadResult result = await HttpDownloader.DownloadAsync(
                _httpClient,
                asset.DownloadUrl,
                asset.Sha256,
                destinationPath,
                progress,
                cancellationToken).ConfigureAwait(false);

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

    private static HttpClient CreateDefaultClient(UpdateSourceOptions options)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All,
        };

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds)),
        };
    }
}