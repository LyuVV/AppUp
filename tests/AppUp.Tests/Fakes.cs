using AppUp;

namespace AppUp.Tests;

internal sealed class FakeUpdateSource : IUpdateSource
{
    public List<ReleaseInfo> Releases { get; set; } = [];

    public List<string> DownloadedAssetNames { get; } = [];

    public List<string> DestinationPaths { get; } = [];

    public DownloadResult? NextDownloadResult { get; set; }

    public bool ThrowOnGet { get; set; }

    public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(CancellationToken cancellationToken = default)
    {
        if (ThrowOnGet)
        {
            throw new InvalidOperationException("source failed");
        }

        return Task.FromResult<IReadOnlyList<ReleaseInfo>>(Releases);
    }

    public async Task<DownloadResult> DownloadAssetAsync(
        ReleaseAsset asset,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        DownloadedAssetNames.Add(asset.Name);
        DestinationPaths.Add(destinationPath);
        if (NextDownloadResult is not null)
        {
            return NextDownloadResult;
        }

        await File.WriteAllTextAsync(destinationPath, "payload", cancellationToken).ConfigureAwait(false);
        return DownloadResult.Success(destinationPath);
    }

    public void Dispose()
    {
    }
}

internal sealed class FakeInstaller : IUpdateInstaller
{
    public List<DownloadedUpdate> Installed { get; } = [];

    public List<bool> RestartFlags { get; } = [];

    public InstallResult Result { get; init; } = InstallResult.Success("installation ok");

    public Task<InstallResult> InstallAsync(
        DownloadedUpdate update,
        bool restart = false,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Installed.Add(update);
        RestartFlags.Add(restart);
        return Task.FromResult(Result);
    }
}