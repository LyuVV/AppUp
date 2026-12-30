namespace AppUp.GitVerse;

/// <summary>Configuration for the GitVerse Releases update source.</summary>
public sealed class GitVerseUpdateOptions
{
    /// <summary>GitVerse repository owner (user or organization). Required.</summary>
    public string? Owner { get; set; }

    /// <summary>GitVerse repository name. Required.</summary>
    public string? Repository { get; set; }

    /// <summary>Optional GitVerse token. When empty, the value is read from <see cref="TokenEnvironmentVariable"/>.</summary>
    public string? Token { get; set; }

    /// <summary>The environment variable holding a GitVerse token. Defaults to "GITVERSE_TOKEN".</summary>
    public string TokenEnvironmentVariable { get; set; } = "GITVERSE_TOKEN";

    /// <summary>HTTP timeout in seconds for source requests. Defaults to 30.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Alternative GitVerse API base address (tests). Defaults to https://api.gitverse.ru.</summary>
    public Uri? ApiBaseAddress { get; set; }

    /// <summary>Maximum number of release pages requested per call. Values below 1 are treated as 1. Defaults to 10.</summary>
    public int MaxPages { get; set; } = 10;
}
