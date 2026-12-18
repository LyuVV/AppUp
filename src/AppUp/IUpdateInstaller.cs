namespace AppUp;

/// <summary>Installs a downloaded update package and optionally restarts the application.</summary>
public interface IUpdateInstaller
{
    /// <summary>
    /// Installs <paramref name="update"/> into the application directory.
    /// The install process waits for the running application to exit, so it must not be invoked on the
    /// updater's own thread when the updater runs inside that application.
    /// </summary>
    Task<InstallResult> InstallAsync(
        DownloadedUpdate update,
        bool restart = false,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}