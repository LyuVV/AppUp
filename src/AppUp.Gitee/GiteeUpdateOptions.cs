namespace AppUp.Gitee;

/// <summary>Configuration for the Gitee Releases update source.</summary>
public sealed class GiteeUpdateOptions
{
    /// <summary>Gitee repository owner (user or organization). Required.</summary>
    public string? Owner { get; set; }

    /// <summary>Gitee repository name. Required.</summary>
    public string? Repository { get; set; }

    /// <summary>Optional Gitee access token. When empty, the value is read from <see cref="TokenEnvironmentVariable"/>.</summary>
    public string? Token { get; set; }

    /// <summary>The environment variable holding a Gitee access token. Defaults to "GITEE_TOKEN".</summary>
    public string TokenEnvironmentVariable { get; set; } = "GITEE_TOKEN";

    /// <summary>HTTP timeout in seconds for source requests. Defaults to 30.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Alternative Gitee API base address (tests). Defaults to https://gitee.com/api/v5.</summary>
    public Uri? ApiBaseAddress { get; set; }

    /// <summary>Maximum number of release pages requested per call. Values below 1 are treated as 1. Defaults to 10.</summary>
    public int MaxPages { get; set; } = 10;
}
