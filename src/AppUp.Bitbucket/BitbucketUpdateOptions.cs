namespace AppUp.Bitbucket;

/// <summary>Configuration for the Bitbucket Cloud update source.</summary>
public sealed class BitbucketUpdateOptions
{
    /// <summary>Bitbucket Cloud workspace ID or slug. Required.</summary>
    public string? Workspace { get; set; }

    /// <summary>Bitbucket Cloud repository slug. Required.</summary>
    public string? Repository { get; set; }

    /// <summary>Optional access token or app password. When empty, the value is read from <see cref="TokenEnvironmentVariable"/>.</summary>
    public string? Token { get; set; }

    /// <summary>
    /// Optional Bitbucket username or Atlassian account email. When set, the token is sent as a
    /// Basic password; otherwise it is sent as a Bearer token.
    /// </summary>
    public string? Username { get; set; }

    /// <summary>The environment variable holding a Bitbucket token. Defaults to "BITBUCKET_TOKEN".</summary>
    public string TokenEnvironmentVariable { get; set; } = "BITBUCKET_TOKEN";

    /// <summary>HTTP timeout in seconds for source requests. Defaults to 30.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Alternative Bitbucket API base address (tests). Defaults to https://api.bitbucket.org/2.0.</summary>
    public Uri? ApiBaseAddress { get; set; }

    /// <summary>Maximum number of pages requested for each tags and downloads feed. Values below 1 are treated as 1. Defaults to 10.</summary>
    public int MaxPages { get; set; } = 10;
}
