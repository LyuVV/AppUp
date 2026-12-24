namespace AppUp;

/// <summary>Coordinates update checks, downloads and installs.</summary>
public interface IUpdater : IDisposable
{
    /// <summary>Checks the source for a version newer than the configured current version.</summary>
    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns release notes for every applicable release newer than the configured current version,
    /// ordered from newest to oldest.
    /// </summary>
    Task<ChangelogResult> GetChangelogAsync(CancellationToken cancellationToken = default);

    /// <summary>Downloads the latest applicable release regardless of the current version.</summary>
    Task<DownloadResult> DownloadLatestAsync(
        string? destinationFilePath = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Downloads the release published under the given tag or version.</summary>
    Task<DownloadResult> DownloadAsync(
        string version,
        string? destinationFilePath = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Installs a downloaded update. Set <paramref name="restart"/> to override the configured auto-restart.</summary>
    Task<InstallResult> InstallAsync(
        DownloadedUpdate update,
        bool? restart = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Checks for a newer version, downloads and installs it in one call.</summary>
    Task<UpdateCheckResult> UpdateAsync(
        string? destinationFilePath = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}