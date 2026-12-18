namespace AppUp;

/// <summary>Describes a release returned by a version source.</summary>
public sealed record ReleaseInfo(
    string TagName,
    string? Name,
    string? HtmlUrl,
    string? Body,
    bool IsPrerelease,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<ReleaseAsset> Assets);

/// <summary>Describes a downloadable file of a release.</summary>
public sealed record ReleaseAsset(
    string Name,
    long Size,
    string? DownloadUrl,
    string? ContentType,
    string? Sha256 = null);