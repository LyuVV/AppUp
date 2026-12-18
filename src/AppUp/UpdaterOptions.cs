namespace AppUp;

/// <summary>
/// Top-level configuration for the updater. Bind from the "Updater" configuration section.
/// </summary>
public sealed class UpdaterOptions
{
    /// <summary>The configuration section name used when binding from appsettings.json.</summary>
    public const string SectionName = "Updater";

    /// <summary>The currently installed application version, e.g. "1.2.0".</summary>
    public string CurrentVersion { get; set; } = string.Empty;

    /// <summary>
    /// Shared-repository tag prefix that identifies this application, e.g. "myapp-".
    /// Releases whose tag does not start with this prefix are ignored. When empty, all tags are considered.
    /// </summary>
    public string TagPrefix { get; set; } = string.Empty;

    /// <summary>
    /// Asset name prefix used to select the file to download, e.g. "myapp".
    /// When empty, the first appropriate asset of the release is used.
    /// </summary>
    public string AssetPrefix { get; set; } = string.Empty;

    /// <summary>
    /// Platform hint (RID-like) that must appear in the selected asset name, e.g. "win-x64".
    /// When empty, any asset matching <see cref="AssetPrefix"/> is acceptable.
    /// </summary>
    public string Rid { get; set; } = string.Empty;

    /// <summary>Whether pre-release versions may be considered the latest release.</summary>
    public bool IncludePrereleases { get; set; }

    /// <summary>Whether the application is restarted automatically after a successful install. Defaults to true.</summary>
    public bool AutoRestart { get; set; } = true;

    /// <summary>Optional absolute path to the application directory. Defaults to the location of the main executable.</summary>
    public string? ApplicationDirectory { get; set; }

    /// <summary>Optional absolute path to the main executable that is restarted after an update. Defaults to the current process executable.</summary>
    public string? MainExecutablePath { get; set; }

    /// <summary>The version source configuration.</summary>
    public UpdateSourceOptions Source { get; set; } = new();
}

/// <summary>Configuration of a single version source.</summary>
public sealed class UpdateSourceOptions
{
    /// <summary>The kind of the version source.</summary>
    public UpdateSourceKind Kind { get; set; } = UpdateSourceKind.GitHub;

    /// <summary>GitHub repository owner. Required when <see cref="Kind"/> is <see cref="UpdateSourceKind.GitHub"/>.</summary>
    public string? Owner { get; set; }

    /// <summary>GitHub repository name. Required when <see cref="Kind"/> is <see cref="UpdateSourceKind.GitHub"/>.</summary>
    public string? Repository { get; set; }

    /// <summary>Optional GitHub token. When empty, the value is read from <see cref="TokenEnvironmentVariable"/>.</summary>
    public string? Token { get; set; }

    /// <summary>The environment variable holding a GitHub token. Defaults to "GITHUB_TOKEN".</summary>
    public string TokenEnvironmentVariable { get; set; } = "GITHUB_TOKEN";

    /// <summary>HTTP timeout in seconds for source requests. Defaults to 30.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Alternative GitHub API base address (tests, GitHub Enterprise). Defaults to https://api.github.com.</summary>
    public Uri? ApiBaseAddress { get; set; }

    /// <summary>The manifest URL. Required when <see cref="Kind"/> is <see cref="UpdateSourceKind.Manifest"/>.</summary>
    public Uri? ManifestUrl { get; set; }
}

/// <summary>The supported version source kinds.</summary>
public enum UpdateSourceKind
{
    /// <summary>GitHub Releases via the REST API.</summary>
    GitHub = 0,

    /// <summary>A version manifest exposed over plain HTTP(S) and described by <see cref="ReleaseManifest"/>.</summary>
    Manifest = 1,
}