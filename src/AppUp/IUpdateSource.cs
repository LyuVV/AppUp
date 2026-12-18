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

internal static class HttpDownloader
{
    /// <summary>Sends a plain GET (no extra headers) and saves the response body to a file.</summary>
    internal static async Task<DownloadResult> DownloadAsync(
        HttpClient httpClient,
        string url,
        string? expectedSha256,
        string destinationPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using HttpResponseMessage response = await httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        return await SaveAsync(response, expectedSha256, destinationPath, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Saves an already-negotiated response body to a file, verifying the SHA-256 hash when expected.</summary>
    internal static async Task<DownloadResult> SaveAsync(
        HttpResponseMessage response,
        string? expectedSha256,
        string destinationPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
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

    internal static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        const int maxLength = 500;
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return body.Length <= maxLength ? body : body[..maxLength] + "...";
    }
}