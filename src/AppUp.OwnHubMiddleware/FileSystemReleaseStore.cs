using System.Security.Cryptography;
using System.Text.Json;

namespace AppUp.OwnHubMiddleware;

internal sealed class FileSystemReleaseStore
{
    internal const string MetadataFileName = "release.json";

    private static readonly JsonSerializerOptions MetadataJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private static readonly char[] InvalidAssetNameCharacters =
    [
        '<', '>', ':', '"', '/', '\\', '|', '?', '*',
    ];

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "CONIN$", "CONOUT$",
    };

    private readonly string _rootPath;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public FileSystemReleaseStore(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            throw new ArgumentException("A storage path is required.", nameof(rootPath));
        }

        _rootPath = Path.GetFullPath(rootPath);
    }

    internal string RootPath => _rootPath;

    public async Task<IReadOnlyList<StoredReleaseMetadata>> ListVersionsAsync(CancellationToken cancellationToken = default)
    {
        List<StoredReleaseMetadata> releases = [];
        if (!Directory.Exists(_rootPath))
        {
            return releases;
        }

        foreach (string directory in Directory.EnumerateDirectories(_rootPath))
        {
            string folderName = Path.GetFileName(directory);
            if (!SemanticVersion.TryParse(folderName, out SemanticVersion parsed)
                || !string.Equals(parsed.ToString(), folderName, StringComparison.Ordinal))
            {
                continue;
            }

            StoredReleaseMetadata? metadata = await ReadMetadataWithLockAsync(directory, folderName, cancellationToken).ConfigureAwait(false);
            if (metadata is not null)
            {
                releases.Add(metadata);
            }
        }

        return releases
            .OrderByDescending(release => SemanticVersion.Parse(release.Version))
            .ToList();
    }

    public async Task<StoredReleaseMetadata?> GetVersionAsync(string version, CancellationToken cancellationToken = default)
    {
        string canonicalVersion = CanonicalizeVersion(version);
        string directory = GetVersionDirectory(canonicalVersion);
        if (!Directory.Exists(directory))
        {
            return null;
        }

        return await ReadMetadataWithLockAsync(directory, canonicalVersion, cancellationToken).ConfigureAwait(false);
    }

    public Task<ReleaseWriteResult> CreateOrUpdateVersionAsync(
        string version,
        string? name,
        string? changelog,
        DateTimeOffset? publishedAt,
        bool prerelease,
        CancellationToken cancellationToken = default)
    {
        return CreateOrUpdateVersionAsync(
            version,
            new ReleaseMetadataUpdate(name, true, changelog, true, publishedAt, prerelease, true),
            cancellationToken);
    }

    public async Task<ReleaseWriteResult> CreateOrUpdateVersionAsync(
        string version,
        ReleaseMetadataUpdate update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        string canonicalVersion = CanonicalizeVersion(version);
        string directory = GetVersionDirectory(canonicalVersion);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(directory);
            StoredReleaseMetadata? existing = await ReadMetadataCoreAsync(directory, canonicalVersion, cancellationToken).ConfigureAwait(false);
            var metadata = new StoredReleaseMetadata
            {
                Version = canonicalVersion,
                Name = update.HasName ? update.Name : existing?.Name,
                Changelog = update.HasChangelog ? update.Changelog : existing?.Changelog,
                PublishedAt = update.PublishedAt ?? existing?.PublishedAt ?? DateTimeOffset.UtcNow,
                Prerelease = update.HasPrerelease ? update.Prerelease : existing?.Prerelease ?? false,
                Assets = existing?.Assets ?? [],
            };

            await WriteMetadataAsync(directory, metadata, cancellationToken).ConfigureAwait(false);
            return new ReleaseWriteResult(metadata, existing is null);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<AssetWriteResult> SaveAssetAsync(
        string version,
        string assetName,
        Stream content,
        string? contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        string canonicalVersion = CanonicalizeVersion(version);
        string validatedName = ValidateAssetName(assetName);
        string directory = GetVersionDirectory(canonicalVersion);
        string metadataPath = Path.Combine(directory, MetadataFileName);
        if (!Directory.Exists(directory) || !File.Exists(metadataPath))
        {
            throw new ReleaseNotFoundException($"Version '{canonicalVersion}' does not exist.");
        }

        string finalPath = GetAssetPath(directory, validatedName);
        string uploadDirectory = Path.Combine(_rootPath, ".uploads");
        Directory.CreateDirectory(uploadDirectory);
        string? tempPath = Path.Combine(uploadDirectory, $"{Guid.NewGuid():N}.upload.tmp");

        try
        {
            (string sha256, long size) = await WriteTempAndHashAsync(content, tempPath, cancellationToken).ConfigureAwait(false);

            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                StoredReleaseMetadata? metadata = await ReadMetadataCoreAsync(directory, canonicalVersion, cancellationToken).ConfigureAwait(false);
                if (metadata is null)
                {
                    throw new ReleaseNotFoundException($"Version '{canonicalVersion}' does not exist.");
                }

                bool existed = metadata.Assets.Any(asset => string.Equals(asset.Name, validatedName, StringComparison.Ordinal))
                    || File.Exists(finalPath);

                string? backupPath = null;
                if (File.Exists(finalPath))
                {
                    backupPath = Path.Combine(directory, $".{Guid.NewGuid():N}.backup.tmp");
                    File.Move(finalPath, backupPath);
                }

                bool movedNewAsset = false;
                try
                {
                    File.Move(tempPath, finalPath);
                    tempPath = null;
                    movedNewAsset = true;

                    var asset = new StoredAssetMetadata
                    {
                        Name = validatedName,
                        Size = size,
                        Sha256 = sha256,
                        ContentType = string.IsNullOrWhiteSpace(contentType) ? null : contentType,
                    };

                    metadata.Assets.RemoveAll(existing => string.Equals(existing.Name, validatedName, StringComparison.Ordinal));
                    metadata.Assets.Add(asset);
                    metadata.Assets = metadata.Assets.OrderBy(item => item.Name, StringComparer.Ordinal).ToList();

                    await WriteMetadataAsync(directory, metadata, cancellationToken).ConfigureAwait(false);
                    if (backupPath is not null)
                    {
                        TryDeleteFile(backupPath);
                    }

                    return new AssetWriteResult(asset, !existed);
                }
                catch
                {
                    if (movedNewAsset)
                    {
                        TryDeleteFile(finalPath);
                    }

                    if (backupPath is not null && File.Exists(backupPath))
                    {
                        TryMoveFile(backupPath, finalPath);
                    }

                    throw;
                }
            }
            finally
            {
                _writeLock.Release();
            }
        }
        finally
        {
            if (tempPath is not null)
            {
                TryDeleteFile(tempPath);
            }
        }
    }

    public async Task<StoredAssetFile?> GetAssetFileAsync(string version, string assetName, CancellationToken cancellationToken = default)
    {
        string canonicalVersion = CanonicalizeVersion(version);
        string validatedName = ValidateAssetName(assetName);
        string directory = GetVersionDirectory(canonicalVersion);
        if (!Directory.Exists(directory))
        {
            return null;
        }

        StoredReleaseMetadata? metadata = await ReadMetadataWithLockAsync(directory, canonicalVersion, cancellationToken).ConfigureAwait(false);
        if (metadata is null)
        {
            return null;
        }

        StoredAssetMetadata? asset = metadata.Assets
            .FirstOrDefault(candidate => string.Equals(candidate.Name, validatedName, StringComparison.Ordinal));
        if (asset is null)
        {
            return null;
        }

        string path = GetAssetPath(directory, asset.Name);
        return File.Exists(path) ? new StoredAssetFile(path, asset.ContentType) : null;
    }

    public async Task<bool> DeleteVersionAsync(string version, CancellationToken cancellationToken = default)
    {
        string canonicalVersion = CanonicalizeVersion(version);
        string directory = GetVersionDirectory(canonicalVersion);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(directory))
            {
                return false;
            }

            Directory.Delete(directory, recursive: true);
            return true;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    internal static string CanonicalizeVersion(string? version)
    {
        if (!SemanticVersion.TryParse(version, out SemanticVersion parsed))
        {
            throw new ArgumentException($"'{version}' is not a valid semantic version.", nameof(version));
        }

        return parsed.ToString();
    }

    internal static string ValidateAssetName(string? assetName)
    {
        if (!IsValidAssetName(assetName, out string reason))
        {
            throw new ArgumentException(reason, nameof(assetName));
        }

        return assetName!;
    }

    internal static bool IsValidAssetName(string? assetName, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(assetName))
        {
            reason = "An asset name is required.";
            return false;
        }

        if (!string.Equals(assetName, assetName.Trim(), StringComparison.Ordinal))
        {
            reason = "The asset name must not start or end with whitespace.";
            return false;
        }

        if (assetName is "." or "..")
        {
            reason = "The asset name is not allowed.";
            return false;
        }

        if (assetName.EndsWith('.'))
        {
            reason = "The asset name must not end with a dot.";
            return false;
        }

        if (assetName.Equals(MetadataFileName, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"The asset name '{MetadataFileName}' is reserved.";
            return false;
        }

        int firstDot = assetName.IndexOf('.');
        string baseName = firstDot >= 0 ? assetName[..firstDot] : assetName;
        if (ReservedDeviceNames.Contains(baseName))
        {
            reason = $"The asset name '{baseName}' is a reserved device name.";
            return false;
        }

        if (assetName.Contains("..", StringComparison.Ordinal))
        {
            reason = "The asset name must not contain '..'.";
            return false;
        }

        foreach (char character in assetName)
        {
            if (char.IsControl(character)
                || Array.IndexOf(InvalidAssetNameCharacters, character) >= 0
                || Array.IndexOf(Path.GetInvalidFileNameChars(), character) >= 0)
            {
                reason = $"The asset name contains an invalid character '{character}'.";
                return false;
            }
        }

        return true;
    }

    private async Task<StoredReleaseMetadata?> ReadMetadataWithLockAsync(
        string directory,
        string canonicalVersion,
        CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadMetadataCoreAsync(directory, canonicalVersion, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<StoredReleaseMetadata?> ReadMetadataCoreAsync(
        string directory,
        string canonicalVersion,
        CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, MetadataFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using FileStream stream = new(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                4096,
                useAsync: true);
            StoredReleaseMetadata? metadata = await JsonSerializer
                .DeserializeAsync<StoredReleaseMetadata>(stream, MetadataJsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (metadata is null)
            {
                return null;
            }

            metadata.Version = canonicalVersion;
            metadata.Assets = metadata.Assets?
                .Where(asset => asset is not null && !string.IsNullOrWhiteSpace(asset.Name))
                .ToList() ?? [];
            return metadata;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private async Task WriteMetadataAsync(
        string directory,
        StoredReleaseMetadata metadata,
        CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, MetadataFileName);
        string tempPath = Path.Combine(directory, $".{Guid.NewGuid():N}.release.tmp");

        try
        {
            await using (FileStream stream = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, metadata, MetadataJsonOptions, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private static async Task<(string Sha256, long Size)> WriteTempAndHashAsync(
        Stream content,
        string tempPath,
        CancellationToken cancellationToken)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        byte[] buffer = new byte[81920];

        await using FileStream output = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        int bytesRead;
        while ((bytesRead = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            hash.AppendData(buffer, 0, bytesRead);
            size += bytesRead;
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return (Convert.ToHexString(hash.GetCurrentHash()).ToLowerInvariant(), size);
    }

    private string GetVersionDirectory(string canonicalVersion)
    {
        string directory = Path.GetFullPath(Path.Combine(_rootPath, canonicalVersion));
        string rootPrefix = _rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootPath
            : _rootPath + Path.DirectorySeparatorChar;
        if (!directory.StartsWith(rootPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException("The version resolves outside the storage directory.", nameof(canonicalVersion));
        }

        return directory;
    }

    private static string GetAssetPath(string versionDirectory, string assetName)
    {
        string path = Path.GetFullPath(Path.Combine(versionDirectory, assetName));
        string directoryPrefix = versionDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? versionDirectory
            : versionDirectory + Path.DirectorySeparatorChar;
        if (!path.StartsWith(directoryPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException("The asset resolves outside the version directory.", nameof(assetName));
        }

        return path;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryMoveFile(string sourcePath, string destinationPath)
    {
        try
        {
            File.Move(sourcePath, destinationPath, overwrite: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed record ReleaseMetadataUpdate(
    string? Name,
    bool HasName,
    string? Changelog,
    bool HasChangelog,
    DateTimeOffset? PublishedAt,
    bool Prerelease,
    bool HasPrerelease);

internal sealed class StoredReleaseMetadata
{
    public string Version { get; set; } = string.Empty;

    public string? Name { get; set; }

    public string? Changelog { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public bool Prerelease { get; set; }

    public List<StoredAssetMetadata> Assets { get; set; } = [];
}

internal sealed class StoredAssetMetadata
{
    public string Name { get; set; } = string.Empty;

    public long Size { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    public string? ContentType { get; set; }
}

internal sealed record ReleaseWriteResult(StoredReleaseMetadata Release, bool Created);

internal sealed record AssetWriteResult(StoredAssetMetadata Asset, bool Created);

internal sealed record StoredAssetFile(string FilePath, string? ContentType);

internal sealed class ReleaseNotFoundException : Exception
{
    public ReleaseNotFoundException(string message)
        : base(message)
    {
    }
}
