namespace AppUp.OwnHub;

/// <summary>Configuration for the OwnHub middleware update source.</summary>
public sealed class OwnHubUpdateOptions
{
    /// <summary>
    /// Base URL of the OwnHub REST API, for example <c>https://updates.example.com/appup/api</c>. Required.
    /// </summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>HTTP timeout in seconds for source requests and asset downloads. Defaults to 30.</summary>
    public int TimeoutSeconds { get; set; } = 30;
}
