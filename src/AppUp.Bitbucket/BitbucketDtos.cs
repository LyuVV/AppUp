using System.Text.Json.Serialization;

namespace AppUp.Bitbucket;

internal sealed class BitbucketPaginatedDto<T>
{
    [JsonPropertyName("values")]
    public List<T>? Values { get; set; }

    [JsonPropertyName("next")]
    public string? Next { get; set; }
}

internal sealed class BitbucketTagDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("date")]
    public DateTimeOffset? Date { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("target")]
    public BitbucketTargetDto? Target { get; set; }

    [JsonPropertyName("links")]
    public BitbucketTagLinksDto? Links { get; set; }

    public ReleaseInfo ToModel(IReadOnlyList<ReleaseAsset> assets)
    {
        string tag = Name ?? string.Empty;
        bool isPrerelease = SemanticVersion.TryParse(tag, out SemanticVersion version) && version.HasPreRelease;
        return new ReleaseInfo(
            tag,
            tag,
            Links?.Html?.Href,
            Message ?? Target?.Message,
            isPrerelease,
            Date ?? Target?.Date,
            assets);
    }
}

internal sealed class BitbucketTargetDto
{
    [JsonPropertyName("date")]
    public DateTimeOffset? Date { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

internal sealed class BitbucketTagLinksDto
{
    [JsonPropertyName("self")]
    public BitbucketLinkDto? Self { get; set; }

    [JsonPropertyName("html")]
    public BitbucketLinkDto? Html { get; set; }
}

internal sealed class BitbucketDownloadDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("created_on")]
    public DateTimeOffset? CreatedOn { get; set; }

    [JsonPropertyName("links")]
    public BitbucketDownloadLinksDto? Links { get; set; }

    [JsonPropertyName("download_url")]
    public string? DownloadUrl { get; set; }
}

internal sealed class BitbucketDownloadLinksDto
{
    [JsonPropertyName("self")]
    public BitbucketLinkDto? Self { get; set; }
}

internal sealed class BitbucketLinkDto
{
    [JsonPropertyName("href")]
    public string? Href { get; set; }
}
