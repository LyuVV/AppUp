using System.Text.Json.Serialization;

namespace AppUp.GitLab;

internal sealed class GitLabReleaseDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("tag_name")]
    public string? TagName { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAt { get; set; }

    [JsonPropertyName("released_at")]
    public DateTimeOffset? ReleasedAt { get; set; }

    [JsonPropertyName("upcoming_release")]
    public bool UpcomingRelease { get; set; }

    [JsonPropertyName("assets")]
    public GitLabAssetsDto? Assets { get; set; }

    [JsonPropertyName("_links")]
    public GitLabLinksDto? Links { get; set; }

    public ReleaseInfo ToModel()
    {
        string tag = TagName ?? string.Empty;
        IReadOnlyList<ReleaseAsset> assets = Assets?.Links?
            .Where(link => !string.IsNullOrWhiteSpace(link.Name))
            .Select(link => new ReleaseAsset(
                link.Name!,
                0,
                string.IsNullOrWhiteSpace(link.DirectAssetUrl) ? link.Url : link.DirectAssetUrl,
                null))
            .ToList() ?? [];

        bool isPrerelease = SemanticVersion.TryParse(tag, out SemanticVersion version) && version.HasPreRelease;

        return new ReleaseInfo(
            tag,
            Name,
            Links?.Self,
            Description,
            isPrerelease,
            ReleasedAt ?? CreatedAt,
            assets);
    }
}

internal sealed class GitLabAssetsDto
{
    [JsonPropertyName("links")]
    public List<GitLabAssetLinkDto>? Links { get; set; }
}

internal sealed class GitLabAssetLinkDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("direct_asset_url")]
    public string? DirectAssetUrl { get; set; }
}

internal sealed class GitLabLinksDto
{
    [JsonPropertyName("self")]
    public string? Self { get; set; }
}
