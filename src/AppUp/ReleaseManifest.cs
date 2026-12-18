using System.Text.Json.Serialization;

namespace AppUp;

/// <summary>
/// Describes a version manifest served by a <see cref="UpdateSourceKind.Manifest"/> source.
/// </summary>
public sealed record ReleaseManifest
{
    /// <summary>The advertised application version.</summary>
    [JsonPropertyName("version")]
    public string? Version { get; set; }

    /// <summary>The release name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>The release notes.</summary>
    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    /// <summary>When the release was published.</summary>
    [JsonPropertyName("publishedAt")]
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Whether this release is a pre-release.</summary>
    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    /// <summary>The downloadable files of this release.</summary>
    [JsonPropertyName("assets")]
    public List<ManifestAsset>? Assets { get; set; }

    /// <summary>Converts the manifest to a <see cref="ReleaseInfo"/> model.</summary>
    public ReleaseInfo ToModel(Uri manifestUrl)
    {
        IReadOnlyList<ReleaseAsset> assets = Assets?
            .Where(asset => !string.IsNullOrWhiteSpace(asset.Url))
            .Select(asset => new ReleaseAsset(
                string.IsNullOrWhiteSpace(asset.Name) ? ManifestAsset.DefaultNameFromUrl(asset.Url!) : asset.Name,
                asset.Size,
                asset.Url,
                asset.ContentType,
                asset.Sha256))
            .ToList() ?? [];

        return new ReleaseInfo(
            Version ?? string.Empty,
            Name,
            manifestUrl.ToString(),
            Notes,
            Prerelease,
            PublishedAt,
            assets);
    }
}

/// <summary>Describes one downloadable file of a version manifest.</summary>
public sealed class ManifestAsset
{
    /// <summary>The file name. Defaults to the last path segment of <see cref="Url"/> when empty.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>The absolute download URL of the file.</summary>
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    /// <summary>Optional SHA-256 hash that the downloaded file must match.</summary>
    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    /// <summary>The file size in bytes.</summary>
    [JsonPropertyName("size")]
    public long Size { get; set; }

    /// <summary>The MIME content type of the file.</summary>
    [JsonPropertyName("contentType")]
    public string? ContentType { get; set; }

    internal static string DefaultNameFromUrl(string url)
    {
        var uri = new Uri(url, UriKind.RelativeOrAbsolute);
        string fileName = Path.GetFileName(uri.IsAbsoluteUri ? uri.LocalPath : url);
        return string.IsNullOrWhiteSpace(fileName) ? "update" : fileName;
    }
}