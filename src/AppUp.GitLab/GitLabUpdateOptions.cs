namespace AppUp.GitLab;

/// <summary>Configuration for the GitLab Releases update source.</summary>
public sealed class GitLabUpdateOptions
{
    /// <summary>GitLab project path with namespace (for example "group/project") or numeric project ID. Required.</summary>
    public string? Project { get; set; }

    /// <summary>Optional GitLab access token. When empty, the value is read from <see cref="TokenEnvironmentVariable"/>.</summary>
    public string? Token { get; set; }

    /// <summary>The environment variable holding a GitLab token. Defaults to "GITLAB_TOKEN".</summary>
    public string TokenEnvironmentVariable { get; set; } = "GITLAB_TOKEN";

    /// <summary>HTTP timeout in seconds for source requests. Defaults to 30.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Alternative GitLab API base address (self-managed GitLab or tests). Defaults to https://gitlab.com/api/v4.</summary>
    public Uri? ApiBaseAddress { get; set; }

    /// <summary>Maximum number of release pages requested per call. Values below 1 are treated as 1. Defaults to 10.</summary>
    public int MaxPages { get; set; } = 10;
}
