## [2.1.0] - 2026-12-25

### Added
- Changelog support: `IUpdater.GetChangelogAsync()` returns a `ChangelogResult` with `ChangelogEntry` items for every applicable release newer than `CurrentVersion`, ordered newest first and honouring `TagPrefix` and `IncludePrereleases`.
- `ChangelogFormatter.ToPlainText()` converts Markdown release notes to plain text for simple dialogs.
- HTTP manifest supports an optional `releases` array for multi-version changelogs (`ManifestRelease`); existing single-release manifests remain supported.

## [2.0.2] - 2026-12-19

### Added
- `DownloadResult.Update` carries the `DownloadedUpdate` (release, selected asset and file path) produced by `DownloadLatestAsync` and `DownloadAsync`, plus a `DownloadResult.Success(DownloadedUpdate)` factory.

### Fixed
- `WindowsUpdateInstaller` launches the restart helper through `cmd.exe` (`ComSpec`) with `/d /c` instead of passing `/c start ...` to the application executable, so restarts after installation actually run the helper script.
- Restart helper scripts escape `%` in application directory and executable names.
- `UpdateAsync` installs the update returned in `DownloadResult.Update` instead of resolving the asset a second time.

## [2.0.1] - 2026-12-19

### Added
- Package icon (`icon.png`, 128x128 PNG) shown on nuget.org.
- CI workflow (`.github/workflows/ci.yml`) and CI/NuGet badges in the README.
- Documentation in the `docs/` folder: configuration reference, step-by-step guides for own-repository and shared-release-repository setups (including CI/CD and tokens), HTTP manifest source and troubleshooting.

### Changed
- Renamed the library and NuGet package to `AppUp`: namespace `AppUp`, package id `AppUp`, DI registration `AddAppUp`.
- Repository moved to https://github.com/LyuVV/AppUp.

## [2.0.0] - 2026-09-25

### Added
- Multi-source support: `IUpdateSource` with GitHub Releases (`GitHubUpdateSource`) and URL version manifests (`ManifestUpdateSource`).
- `UpdaterOptions` (bindable from the `Updater:` section) with `TagPrefix`, `AssetPrefix`, `Rid`, `IncludePrereleases` and `AutoRestart`.
- Asset selection by name prefix and platform (RID) hint.
- Downloads with SHA-256 verification and progress reporting.
- `WindowsUpdateInstaller`: zip/single-file installation with automatic restart via a detached helper process.
- `IUpdater` orchestrator: `CheckForUpdatesAsync`, `DownloadLatestAsync`, `DownloadAsync`, `InstallAsync`, `UpdateAsync`.
- Dependency injection registration via `AddAppUp`.

### Changed
- `GitHubUpdateOptions`, `GitHubUpdateChecker`, `IUpdateChecker` and `AddAppUpdateChecker` are replaced by the new v2 API above.
- Update checks now throw on transport/API errors at the source level; the `Updater` turns them into failed results.

## [1.0.0] - 2026-09-24

### Added
- `IUpdateChecker` and `GitHubUpdateChecker` for checking application updates against GitHub Releases.
- Semantic Versioning 2.0.0 comparison (`SemanticVersion`) with optional `v`/`V` tag prefix support.
- Configurable options via `GitHubUpdateOptions`, bindable from the `AppUpdate:` configuration section.
- Optional GitHub token support (via options or the `GITHUB_TOKEN` environment variable).
- Dependency injection registration (`AddAppUpdateChecker`).
- Sample console application using System.CommandLine.
- xUnit test suite covering version comparison and HTTP behavior.