namespace AppUp.GitHub;

/// <summary>Configuration for the GitHub Releases update source.</summary>
public sealed class GitHubUpdateOptions
{
    /// <summary>GitHub repository owner. Required.</summary>
    public string? Owner { get; set; }

    /// <summary>GitHub repository name. Required.</summary>
    public string? Repository { get; set; }

    /// <summary>Optional GitHub token. When empty, the value is read from <see cref="TokenEnvironmentVariable"/>.</summary>
    public string? Token { get; set; }

    /// <summary>The environment variable holding a GitHub token. Defaults to "GITHUB_TOKEN".</summary>
    public string TokenEnvironmentVariable { get; set; } = "GITHUB_TOKEN";

    /// <summary>HTTP timeout in seconds for source requests. Defaults to 30.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Alternative GitHub API base address (tests, GitHub Enterprise). Defaults to https://api.github.com.</summary>
    public Uri? ApiBaseAddress { get; set; }

    /// <summary>Maximum number of release pages requested per call. Values below 1 are treated as 1. Defaults to 10.</summary>
    public int MaxPages { get; set; } = 10;
}
