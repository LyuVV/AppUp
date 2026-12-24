using System.Text.Json.Serialization;

namespace AppUp.GitHub;

internal sealed class GitHubReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string? TagName { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    [JsonPropertyName("published_at")]
    public DateTimeOffset? PublishedAt { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubAssetDto>? Assets { get; set; }

    public ReleaseInfo ToModel()
    {
        IReadOnlyList<ReleaseAsset> assets = Assets?
            .Select(asset => new ReleaseAsset(
                asset.Name ?? TagName ?? string.Empty,
                asset.Size,
                asset.DownloadUrl,
                asset.ContentType))
            .ToList() ?? [];

        return new ReleaseInfo(
            TagName ?? string.Empty,
            Name,
            HtmlUrl,
            Body,
            Prerelease,
            PublishedAt,
            assets);
    }
}

internal sealed class GitHubAssetDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string? DownloadUrl { get; set; }

    [JsonPropertyName("content_type")]
    public string? ContentType { get; set; }
}
