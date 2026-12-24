using System.Text.Json.Serialization;

namespace AppUp.GitVerse;

internal sealed class GitVerseReleaseDto
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("tag_name")]
    public string? TagName { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; set; }

    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAt { get; set; }

    [JsonPropertyName("published_at")]
    public DateTimeOffset? PublishedAt { get; set; }

    [JsonPropertyName("assets")]
    public List<GitVerseAssetDto>? Assets { get; set; }

    public ReleaseInfo ToModel()
    {
        IReadOnlyList<ReleaseAsset> assets = Assets?
            .Select(asset => new ReleaseAsset(
                asset.Name ?? TagName ?? string.Empty,
                asset.Size,
                string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl) ? asset.Url : asset.BrowserDownloadUrl,
                asset.ContentType))
            .ToList() ?? [];

        return new ReleaseInfo(
            TagName ?? string.Empty,
            Name,
            HtmlUrl,
            Body,
            Prerelease,
            PublishedAt ?? CreatedAt,
            assets);
    }
}

internal sealed class GitVerseAssetDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string? BrowserDownloadUrl { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("content_type")]
    public string? ContentType { get; set; }
}
