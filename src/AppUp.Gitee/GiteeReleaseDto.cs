using System.Text.Json.Serialization;

namespace AppUp.Gitee;

internal sealed class GiteeReleaseDto
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("tag_name")]
    public string? TagName { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAt { get; set; }

    [JsonPropertyName("assets")]
    public List<GiteeAssetDto>? Assets { get; set; }

    public ReleaseInfo ToModel()
    {
        IReadOnlyList<ReleaseAsset> assets = Assets?
            .Where(asset => !string.IsNullOrWhiteSpace(asset.Name) || !string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
            .Select(asset => new ReleaseAsset(
                asset.Name ?? TagName ?? string.Empty,
                asset.Size,
                asset.BrowserDownloadUrl,
                null))
            .ToList() ?? [];

        return new ReleaseInfo(
            TagName ?? string.Empty,
            Name,
            null,
            Body,
            Prerelease,
            CreatedAt,
            assets);
    }
}

internal sealed class GiteeAssetDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string? BrowserDownloadUrl { get; set; }
}
