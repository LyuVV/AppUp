using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp;

/// <summary>
/// Coordinates update checks, downloads and installs using an <see cref="IUpdateSource"/>
/// and an <see cref="IUpdateInstaller"/>.
/// </summary>
public sealed class Updater : IUpdater
{
    private readonly ILogger _logger;
    private readonly IUpdateSource _source;
    private readonly IUpdateInstaller _installer;
    private readonly UpdaterOptions _options;
    private readonly string _tagPrefix;
    private readonly string _assetPrefix;
    private readonly string _rid;

    /// <summary>
    /// Creates a new updater.
    /// </summary>
    /// <param name="source">The version source.</param>
    /// <param name="installer">The installer used to apply downloaded updates.</param>
    /// <param name="options">Updater options.</param>
    /// <param name="logger">Optional logger.</param>
    public Updater(
        IUpdateSource source,
        IUpdateInstaller installer,
        UpdaterOptions options,
        ILogger<Updater>? logger = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? NullLogger<Updater>.Instance;
        _tagPrefix = options.TagPrefix ?? string.Empty;
        _assetPrefix = options.AssetPrefix ?? string.Empty;
        _rid = options.Rid ?? string.Empty;
    }

    /// <inheritdoc />
    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        string current = NormalizeCurrentVersion();
        try
        {
            IReadOnlyList<ReleaseInfo> releases = await _source.GetReleasesAsync(cancellationToken).ConfigureAwait(false);
            ReleaseInfo? latest = LatestCandidate(releases);

            if (latest is null)
            {
                return UpdateCheckResult.Success(current, null, false, "No applicable release was found.");
            }

            bool isUpdate = IsNewerThanCurrent(latest);
            if (isUpdate && !HasAssetForRid(latest))
            {
                string rid = ResolveRid();
                string reason = string.IsNullOrWhiteSpace(rid)
                    ? $"Update available: {latest.TagName}, but no asset matches prefix '{_assetPrefix}'."
                    : $"Update available: {latest.TagName}, but no asset matches prefix '{_assetPrefix}' and RID '{rid}'.";
                return UpdateCheckResult.Success(current, latest, false, reason);
            }

            return UpdateCheckResult.Success(
                current,
                latest,
                isUpdate,
                isUpdate ? $"Update available: {latest.TagName}." : $"You are up to date ({current}).");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Update check failed.");
            return UpdateCheckResult.Failed(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ChangelogResult> GetChangelogAsync(CancellationToken cancellationToken = default)
    {
        string current = NormalizeCurrentVersion();
        try
        {
            IReadOnlyList<ReleaseInfo> releases = await _source.GetReleasesAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<ChangelogEntry> entries = BuildChangelog(current, releases);
            _logger.LogDebug("Changelog contains {Count} release(s) newer than {CurrentVersion}.", entries.Count, current);
            return ChangelogResult.Success(current, entries);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Changelog retrieval failed.");
            return ChangelogResult.Failed(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<DownloadResult> DownloadLatestAsync(
        string? destinationFilePath = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            ReleaseInfo? latest = await FindLatestCandidateAsync(cancellationToken).ConfigureAwait(false);
            if (latest is null)
            {
                return DownloadResult.Failed("No applicable release was found.");
            }

            return await DownloadReleaseAsync(latest, destinationFilePath, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Download failed.");
            return DownloadResult.Failed(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<DownloadResult> DownloadAsync(
        string version,
        string? destinationFilePath = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        try
        {
            IReadOnlyList<ReleaseInfo> releases = await _source.GetReleasesAsync(cancellationToken).ConfigureAwait(false);
            ReleaseInfo? release = releases.FirstOrDefault(candidate => VersionMatches(candidate, version));

            if (release is null)
            {
                return DownloadResult.Failed($"Release '{version}' was not found.");
            }

            return await DownloadReleaseAsync(release, destinationFilePath, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Download of '{Version}' failed.", version);
            return DownloadResult.Failed(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<InstallResult> InstallAsync(
        DownloadedUpdate update,
        bool? restart = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        bool doRestart = restart ?? _options.AutoRestart;
        return await _installer.InstallAsync(update, doRestart, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<UpdateCheckResult> UpdateAsync(
        string? destinationFilePath = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string current = NormalizeCurrentVersion();
        try
        {
            ReleaseInfo? latest = await FindLatestCandidateAsync(cancellationToken).ConfigureAwait(false);
            if (latest is null || !IsNewerThanCurrent(latest))
            {
                return UpdateCheckResult.Success(current, latest, false, "You are up to date.");
            }

            DownloadResult download = await DownloadReleaseAsync(latest, destinationFilePath, progress, cancellationToken)
                .ConfigureAwait(false);
            if (!download.Succeeded)
            {
                return UpdateCheckResult.Failed(download.Error ?? "Download failed.");
            }

            if (download.Update is not { } update)
            {
                return UpdateCheckResult.Failed("Download did not return update details.");
            }

            InstallResult install = await InstallAsync(update, null, progress, cancellationToken).ConfigureAwait(false);
            if (!install.Succeeded)
            {
                return UpdateCheckResult.Failed(install.Message ?? "Install failed.");
            }

            return UpdateCheckResult.Success(current, latest, true, install.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Update failed.");
            return UpdateCheckResult.Failed(exception.Message);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _source.Dispose();

    private string NormalizeCurrentVersion() => _options.CurrentVersion?.Trim() ?? string.Empty;

    private async Task<ReleaseInfo?> FindLatestCandidateAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ReleaseInfo> releases = await _source.GetReleasesAsync(cancellationToken).ConfigureAwait(false);
        return LatestCandidate(releases);
    }

    private ReleaseInfo? LatestCandidate(IReadOnlyList<ReleaseInfo> releases)
    {
        ReleaseInfo? candidate = null;
        SemanticVersion? candidateVersion = null;

        foreach (ReleaseInfo release in releases)
        {
            if (!TryGetApplicableVersion(release, out SemanticVersion version))
            {
                continue;
            }

            if (candidate is null || version > candidateVersion!.Value)
            {
                candidate = release;
                candidateVersion = version;
            }
        }

        return candidate;
    }

    private IReadOnlyList<ChangelogEntry> BuildChangelog(string current, IReadOnlyList<ReleaseInfo> releases)
    {
        SemanticVersion? currentVersion = SemanticVersion.TryParse(current, out SemanticVersion parsedCurrent)
            ? parsedCurrent
            : null;

        List<(SemanticVersion Version, ReleaseInfo Release)> candidates = [];
        foreach (ReleaseInfo release in releases)
        {
            if (!TryGetApplicableVersion(release, out SemanticVersion version))
            {
                continue;
            }

            if (currentVersion is { } parsed && version <= parsed)
            {
                continue;
            }

            candidates.Add((version, release));
        }

        return candidates
            .OrderByDescending(candidate => candidate.Version)
            .DistinctBy(candidate => candidate.Version)
            .Select(candidate => new ChangelogEntry(candidate.Version, candidate.Release))
            .ToList();
    }

    private bool TryGetApplicableVersion(ReleaseInfo release, out SemanticVersion version)
    {
        version = default;
        if (!_options.IncludePrereleases && release.IsPrerelease)
        {
            return false;
        }

        return SemanticVersion.TryParse(StripTagPrefix(release.TagName), out version);
    }

    private bool HasAssetForRid(ReleaseInfo release) =>
        AssetSelector.SelectAsset(release, _assetPrefix, ResolveRid(), requireRidMatch: true) is not null;

    private string ResolveRid()
    {
        if (!string.IsNullOrWhiteSpace(_rid))
        {
            return _rid;
        }

        if (!OperatingSystem.IsWindows())
        {
            return string.Empty;
        }

        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "win-x64",
            Architecture.X86 => "win-x86",
            Architecture.Arm64 => "win-arm64",
            Architecture.Arm => "win-arm",
            _ => string.Empty,
        };
    }

    private bool IsNewerThanCurrent(ReleaseInfo release)
    {
        string current = NormalizeCurrentVersion();
        if (string.IsNullOrWhiteSpace(current))
        {
            return true;
        }

        if (!SemanticVersion.TryParse(StripTagPrefix(release.TagName), out SemanticVersion releaseVersion))
        {
            return false;
        }

        return !SemanticVersion.TryParse(current, out SemanticVersion currentVersion) || releaseVersion > currentVersion;
    }

    private bool VersionMatches(ReleaseInfo release, string version)
    {
        if (release.TagName.Equals(version, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string stripped = StripTagPrefix(release.TagName);
        return stripped.Equals(version, StringComparison.OrdinalIgnoreCase)
            || (SemanticVersion.TryParse(stripped, out SemanticVersion a) 
                && SemanticVersion.TryParse(version, out SemanticVersion b) && a == b);
    }

    private string StripTagPrefix(string tagName)
    {
        return tagName.StartsWith(_tagPrefix, StringComparison.OrdinalIgnoreCase)
            ? tagName[_tagPrefix.Length..]
            : tagName;
    }

    private async Task<DownloadResult> DownloadReleaseAsync(
        ReleaseInfo release,
        string? destinationFilePath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        ReleaseAsset? asset = AssetSelector.SelectAsset(release, _assetPrefix, ResolveRid());
        if (asset is null)
        {
            return DownloadResult.Failed(
                $"Release '{release.TagName}' has no asset matching prefix '{_assetPrefix}' and RID '{ResolveRid()}'.");
        }

        string destination = destinationFilePath ?? Path.Combine(Path.GetTempPath(), asset.Name);
        string? directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _logger.LogInformation("Downloading {Asset} ({Size} bytes).", asset.Name, asset.Size);
        DownloadResult result = await _source
            .DownloadAssetAsync(asset, destination, progress, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return result;
        }

        string filePath = string.IsNullOrWhiteSpace(result.FilePath) ? destination : result.FilePath;
        return result with { Update = new DownloadedUpdate(release, asset, filePath) };
    }
}

/// <summary>
    /// Selects the asset of a release that matches a name prefix and an optional platform (RID) hint.
    /// </summary>
    internal static class AssetSelector
    {
        /// <summary>
        /// Selects the first asset whose name starts with <paramref name="assetPrefix"/> (empty matches all).
        /// When <paramref name="rid"/> is not empty, an asset containing the RID is preferred; otherwise
        /// the first matching asset is used. When <paramref name="requireRidMatch"/> is true and
        /// <paramref name="rid"/> is not empty, an asset must contain the RID or null is returned.
        /// </summary>
        internal static ReleaseAsset? SelectAsset(ReleaseInfo release, string assetPrefix, string rid, bool requireRidMatch = false)
        {
            List<ReleaseAsset> candidates = release.Assets
                .Where(asset => !string.IsNullOrWhiteSpace(asset.Name))
                .ToList();

            if (!string.IsNullOrWhiteSpace(assetPrefix))
            {
                candidates = candidates
                    .Where(asset => asset.Name.StartsWith(assetPrefix, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (candidates.Count == 0)
                {
                    return null;
                }
            }

            if (requireRidMatch && !string.IsNullOrWhiteSpace(rid))
            {
                return candidates.FirstOrDefault(asset => asset.Name.Contains(rid, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(rid))
            {
                ReleaseAsset? ridMatch = candidates
                    .FirstOrDefault(asset => asset.Name.Contains(rid, StringComparison.OrdinalIgnoreCase));
                if (ridMatch is not null)
                {
                    return ridMatch;
                }
            }

            return candidates.Count == 0 ? null : candidates[0];
        }
    }