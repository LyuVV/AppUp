namespace AppUp;

/// <summary>Release notes of one version in the changelog between the current and the latest release.</summary>
/// <param name="Version">The parsed version of the release.</param>
/// <param name="Release">The full release information, including its raw notes in <see cref="ReleaseInfo.Body"/>.</param>
public sealed record ChangelogEntry(SemanticVersion Version, ReleaseInfo Release)
{
    /// <summary>The release tag as published by the source.</summary>
    public string TagName => Release.TagName;

    /// <summary>The human-readable release name, if provided.</summary>
    public string? Name => Release.Name;

    /// <summary>The raw release notes (usually Markdown), if provided.</summary>
    public string? Notes => Release.Body;

    /// <summary>When the release was published, if known.</summary>
    public DateTimeOffset? PublishedAt => Release.PublishedAt;

    /// <summary>Whether the release is marked as a pre-release.</summary>
    public bool IsPrerelease => Release.IsPrerelease;

    /// <summary>A link to the release page, if provided.</summary>
    public string? HtmlUrl => Release.HtmlUrl;
}
