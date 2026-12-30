using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace AppUp;

/// <summary>Checks whether a newer application version is available and downloads and installs it.</summary>
public interface IUpdateSource : IDisposable
{
    /// <summary>Returns the releases advertised by the source, newest first.</summary>
    Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads an asset to <paramref name="destinationPath"/>.
    /// When the asset declares a SHA-256 hash, the downloaded file is verified against it.
    /// </summary>
    Task<DownloadResult> DownloadAssetAsync(
        ReleaseAsset asset,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>HTTP helpers shared by update source providers.</summary>
public static class HttpDownloader
{
    /// <summary>Creates an HTTP client with a pooled connection handler and the specified timeout.</summary>
    /// <param name="timeoutSeconds">Timeout in seconds; values below 1 are treated as 1.</param>
    public static HttpClient CreateDefaultClient(int timeoutSeconds)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All,
        };

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)),
        };
    }

    /// <summary>Sends a plain GET (no extra headers) and saves the response body to a file.</summary>
    /// <param name="httpClient">The HTTP client used to send the request.</param>
    /// <param name="url">The absolute download URL.</param>
    /// <param name="expectedSha256">Optional expected SHA-256 hash in hexadecimal form.</param>
    /// <param name="destinationPath">The local file path to write.</param>
    /// <param name="progress">Optional download progress in the range 0 to 1.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<DownloadResult> DownloadAsync(
        HttpClient httpClient,
        string url,
        string? expectedSha256,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await DownloadAsync(
            httpClient,
            request,
            expectedSha256,
            destinationPath,
            progress,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a prepared GET request and saves the response body to a file, verifying the SHA-256 hash when expected.</summary>
    /// <param name="httpClient">The HTTP client used to send the request.</param>
    /// <param name="request">The request to send. The caller remains responsible for disposing it.</param>
    /// <param name="expectedSha256">Optional expected SHA-256 hash in hexadecimal form.</param>
    /// <param name="destinationPath">The local file path to write.</param>
    /// <param name="progress">Optional download progress in the range 0 to 1.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<DownloadResult> DownloadAsync(
        HttpClient httpClient,
        HttpRequestMessage request,
        string? expectedSha256,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(request);

        using HttpResponseMessage response = await httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        return await SaveAsync(response, expectedSha256, destinationPath, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Saves an already-negotiated response body to a file, verifying the SHA-256 hash when expected.</summary>
    /// <param name="response">The HTTP response whose content is saved.</param>
    /// <param name="expectedSha256">Optional expected SHA-256 hash in hexadecimal form.</param>
    /// <param name="destinationPath">The local file path to write.</param>
    /// <param name="progress">Optional download progress in the range 0 to 1.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<DownloadResult> SaveAsync(
        HttpResponseMessage response,
        string? expectedSha256,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(destinationPath);

        if (!response.IsSuccessStatusCode)
        {
            string body = await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
            return DownloadResult.Failed(
                $"Download failed with status {(int)response.StatusCode} ({response.ReasonPhrase ?? "unknown"}). {body}");
        }

        string? expected = string.IsNullOrWhiteSpace(expectedSha256) ? null : expectedSha256.Trim();

        await using FileStream fileStream = new(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        long totalBytes = response.Content.Headers.ContentLength ?? -1;
        long totalRead = 0;
        byte[] buffer = new byte[81920];

        await using Stream responseStream = await response
            .Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using IncrementalHash? hasher = expected is null
            ? null
            : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        int bytesRead;
        while ((bytesRead = await responseStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            hasher?.AppendData(buffer, 0, bytesRead);
            totalRead += bytesRead;
            if (totalBytes > 0)
            {
                progress?.Report(Math.Min(1d, (double)totalRead / totalBytes));
            }
        }

        await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);

        if (hasher is not null)
        {
            string actual = Convert.ToHexString(hasher.GetCurrentHash());
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                fileStream.Dispose();
                try
                {
                    File.Delete(destinationPath);
                }
                catch (IOException)
                {
                }

                return DownloadResult.Failed($"SHA-256 mismatch: expected {expected}, got {actual}.");
            }
        }

        progress?.Report(1d);
        return DownloadResult.Success(destinationPath);
    }

    /// <summary>Reads the response body for error reporting, truncating it to 500 characters.</summary>
    /// <param name="response">The HTTP response to read.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<string> ReadBodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        const int maxLength = 500;
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return body.Length <= maxLength ? body : body[..maxLength] + "...";
    }

    /// <summary>
    /// Returns the next page URL advertised by the response, using the <c>Link</c> header with
    /// <c>rel="next"</c> first and the GitLab-style <c>X-Next-Page</c> header as a fallback.
    /// Returns <see langword="null"/> when the response has no next page.
    /// </summary>
    /// <param name="response">The HTTP response whose headers are inspected.</param>
    /// <param name="currentUrl">
    /// The URL of the request that produced <paramref name="response"/>, used to resolve relative
    /// links and to build the URL for <c>X-Next-Page</c>. When omitted, the response's request
    /// message URL is used.
    /// </param>
    public static Uri? GetNextPageUrl(HttpResponseMessage response, Uri? currentUrl = null)
    {
        ArgumentNullException.ThrowIfNull(response);

        currentUrl ??= response.RequestMessage?.RequestUri;
        if (response.Headers.TryGetValues("Link", out IEnumerable<string>? linkValues) && linkValues is not null)
        {
            foreach (string header in linkValues)
            {
                foreach ((string target, string rel) in ParseLinkHeader(header))
                {
                    if (!rel.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Contains("next", StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (Uri.TryCreate(currentUrl, target, out Uri? nextUrl)
                        && IsSafeNextPageUrl(currentUrl, nextUrl))
                    {
                        return nextUrl;
                    }
                }
            }
        }

        if (response.Headers.TryGetValues("X-Next-Page", out IEnumerable<string>? nextPageValues)
            && nextPageValues is not null)
        {
            string? rawNextPage = nextPageValues.FirstOrDefault();
            if (currentUrl is not null
                && int.TryParse(rawNextPage, NumberStyles.Integer, CultureInfo.InvariantCulture, out int nextPage)
                && nextPage > 0)
            {
                Uri candidate = WithPageQuery(currentUrl, nextPage);
                if (IsSafeNextPageUrl(currentUrl, candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Validates a pagination URL before it is requested: only absolute HTTP(S) links on the same
    /// origin as the current page are accepted, and self-links are rejected.
    /// </summary>
    /// <param name="currentUrl">The URL of the page that advertised the next link.</param>
    /// <param name="nextUrl">The resolved next-page URL.</param>
    public static bool IsSafeNextPageUrl(Uri? currentUrl, Uri nextUrl)
    {
        ArgumentNullException.ThrowIfNull(nextUrl);
        if (!nextUrl.IsAbsoluteUri)
        {
            return false;
        }

        if (!string.Equals(nextUrl.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(nextUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (currentUrl is null || !currentUrl.IsAbsoluteUri)
        {
            return true;
        }

        return nextUrl != currentUrl
            && string.Equals(nextUrl.Scheme, currentUrl.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(nextUrl.Host, currentUrl.Host, StringComparison.OrdinalIgnoreCase)
            && nextUrl.Port == currentUrl.Port;
    }

    private static List<(string Target, string Rel)> ParseLinkHeader(string header)
    {
        var links = new List<(string Target, string Rel)>();
        int index = 0;
        while (index < header.Length)
        {
            int open = header.IndexOf('<', index);
            if (open < 0)
            {
                break;
            }

            int close = header.IndexOf('>', open + 1);
            if (close < 0)
            {
                break;
            }

            string target = header[(open + 1)..close].Trim();
            int cursor = close + 1;
            bool inQuotes = false;
            while (cursor < header.Length)
            {
                char character = header[cursor];
                if (character == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (character == ',' && !inQuotes)
                {
                    break;
                }

                cursor++;
            }

            string parameters = header[(close + 1)..cursor];
            string? rel = ExtractRel(parameters);
            if (!string.IsNullOrWhiteSpace(target) && !string.IsNullOrWhiteSpace(rel))
            {
                links.Add((target, rel));
            }

            index = cursor + 1;
        }

        return links;
    }

    private static string? ExtractRel(string parameters)
    {
        foreach (string parameter in parameters.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = parameter.Trim();
            int equals = trimmed.IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            string name = trimmed[..equals].Trim();
            if (!string.Equals(name, "rel", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string value = trimmed[(equals + 1)..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1];
            }

            return value;
        }

        return null;
    }

    private static Uri WithPageQuery(Uri uri, int page)
    {
        string query = uri.Query.TrimStart('?');
        var parts = query
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !string.Equals(part.Split('=', 2)[0], "page", StringComparison.OrdinalIgnoreCase))
            .ToList();
        parts.Add($"page={page.ToString(CultureInfo.InvariantCulture)}");

        var builder = new UriBuilder(uri)
        {
            Query = string.Join('&', parts),
        };
        return builder.Uri;
    }
}
