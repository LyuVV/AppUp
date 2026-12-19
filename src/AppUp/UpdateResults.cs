namespace AppUp;

/// <summary>The outcome of an update check.</summary>
/// <param name="Succeeded">Whether the check completed without transport or API errors.</param>
/// <param name="CurrentVersion">The version the check was made against.</param>
/// <param name="LatestRelease">The latest release found by the source, if any.</param>
/// <param name="IsUpdateAvailable">Whether the latest release is newer than the current version.</param>
/// <param name="Message">An optional informational or error message.</param>
public sealed record UpdateCheckResult(
    bool Succeeded,
    string CurrentVersion,
    ReleaseInfo? LatestRelease,
    bool IsUpdateAvailable,
    string? Message)
{
    /// <summary>Creates a successful check result.</summary>
    public static UpdateCheckResult Success(
        string currentVersion,
        ReleaseInfo? latestRelease,
        bool isUpdateAvailable,
        string? message) =>
        new(true, currentVersion, latestRelease, isUpdateAvailable, message);

    /// <summary>Creates a failed check result carrying an error message.</summary>
    public static UpdateCheckResult Failed(string error) =>
        new(false, string.Empty, null, false, error);
}

/// <summary>The outcome of a download operation.</summary>
/// <param name="Succeeded">Whether the download completed successfully.</param>
/// <param name="FilePath">The local path of the downloaded file on success.</param>
/// <param name="Error">An error message on failure.</param>
public sealed record DownloadResult(bool Succeeded, string? FilePath, string? Error)
{
    /// <summary>
    /// The downloaded release, the selected asset and the local file path on success; <see langword="null"/>
    /// on failure or when the result was created manually. Pass it to <see cref="IUpdater.InstallAsync"/>
    /// to install the downloaded update.
    /// </summary>
    public DownloadedUpdate? Update { get; init; }

    /// <summary>Creates a successful download result.</summary>
    public static DownloadResult Success(string filePath) => new(true, filePath, null);

    /// <summary>Creates a successful download result carrying the downloaded update context.</summary>
    public static DownloadResult Success(DownloadedUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return new(true, update.FilePath, null) { Update = update };
    }

    /// <summary>Creates a failed download result carrying an error message.</summary>
    public static DownloadResult Failed(string error) => new(false, null, error);
}

/// <summary>A release downloaded to a local file.</summary>
public sealed record DownloadedUpdate(ReleaseInfo Release, ReleaseAsset Asset, string FilePath);

/// <summary>The outcome of an install operation.</summary>
public sealed record InstallResult(bool Succeeded, string? Message)
{
    /// <summary>Creates a successful install result.</summary>
    public static InstallResult Success(string message) => new(true, message);

    /// <summary>Creates a failed install result carrying an error message.</summary>
    public static InstallResult Failed(string error) => new(false, error);
}