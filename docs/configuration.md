# Configuration reference

`UpdaterOptions` is bound from the `Updater` section of `appsettings.json` by
`services.AddAppUp(configuration)`. The same options can be configured in code with
`services.AddAppUp(o => { ... })` or by constructing `Updater` manually.

Version providers are separate packages (`AppUp.GitHub`, `AppUp.GitLab`, `AppUp.Bitbucket`,
`AppUp.GitVerse`, `AppUp.Gitee`, `AppUp.OwnHub`); register the provider you use in addition to
`AddAppUp`. The built-in `Manifest` source needs no extra package. See [providers.md](providers.md)
for provider options, endpoints and limitations.

## `Updater` section

```json
{
  "Updater": {
    "CurrentVersion": "1.2.0",
    "TagPrefix": "myapp-",
    "AssetPrefix": "myapp",
    "Rid": "win-x64",
    "IncludePrereleases": false,
    "AutoRestart": true,
    "ApplicationDirectory": null,
    "MainExecutablePath": null,
    "Source": {
      "Kind": "GitHub",
      "Owner": "myorg",
      "Repository": "MyApp",
      "TokenEnvironmentVariable": "APPUP_GITHUB_TOKEN",
      "TimeoutSeconds": 30
    }
  }
}
```

| Key | Default | Description |
|---|---|---|
| `CurrentVersion` | `""` | Version of the running application, compared as Semantic Version 2.0.0. When empty, any valid release is treated as newer. |
| `TagPrefix` | `""` | Application-specific tag prefix in a shared release repository, e.g. `myapp-`. Stripped from the tag (case-insensitively) before parsing the version. |
| `AssetPrefix` | `""` | Prefix of the asset file name to download, e.g. `myapp`. Matching is case-insensitive. When empty, any asset is a candidate. |
| `Rid` | `""` | Platform hint that must appear in the asset name, e.g. `win-x64`. When empty, it is auto-detected from the process architecture on Windows (see below). |
| `IncludePrereleases` | `false` | When `false`, releases marked as pre-release are skipped. |
| `AutoRestart` | `true` | Whether the application is restarted after a successful install. Can be overridden per `InstallAsync(update, restart: ...)` call. |
| `ApplicationDirectory` | `null` | Absolute path of the directory to install into. Defaults to the directory of `MainExecutablePath`. |
| `MainExecutablePath` | `null` | Absolute path of the main executable that is restarted after an update. Defaults to the current process executable. |
| `Source` | Manifest | Version source options (see below). |

### `Source` options

Core options are read from `Updater:Source` by `AppUp`:

| Key | Default | Description |
|---|---|---|
| `Kind` | `Manifest` | Provider kind, compared case-insensitively: `Manifest` (built in) or a kind registered by a provider package such as `GitHub`, `GitLab`, `Bitbucket`, `GitVerse`, `Gitee`, `OwnHub`. Resolving an unknown or unregistered kind throws `InvalidOperationException`. |
| `TimeoutSeconds` | `30` | HTTP timeout for source requests and asset downloads. Provider packages also bind their own `TimeoutSeconds` from `Updater:Source`. |
| `ManifestUrl` | `null` | Absolute URL of the JSON manifest. Required for `Manifest`. |

Provider-specific keys (`Owner`, `Repository`, `Project`, `Workspace`, `Token`,
`TokenEnvironmentVariable`, `ApiBaseAddress`, `MaxPages`, `BaseUrl`, ...) belong to the provider
package that binds them from the same `Updater:Source` section. See [providers.md](providers.md)
for the full option tables and authentication behavior of each provider.

## Changelog

- `GetChangelogAsync()` loads all applicable releases newer than `CurrentVersion` and orders them
  from newest to oldest by Semantic Version. Releases equal to or older than `CurrentVersion` and
  invalid tags are omitted; a version is listed once even if the source returns duplicates.
- When `CurrentVersion` is empty or is not a valid Semantic Version, every applicable release is
  returned. When no newer release exists, the result succeeds with an empty `Entries` list.
- `TagPrefix`, `IncludePrereleases` and source failures follow the same rules as
  `CheckForUpdatesAsync()`. `ChangelogEntry.Notes` is the raw release body/notes; use
  `ChangelogFormatter.ToPlainText()` to strip common Markdown markers for plain dialogs.
- Release-based providers (GitHub, GitLab, GitVerse, Gitee, OwnHub) use the same release list as
  update checks. Bitbucket Cloud uses repository tags. For the manifest source, intermediate versions
  require the optional multi-version `releases` list described in
  [manifest-source.md](manifest-source.md).

## Provider behavior

Each release-feed provider (GitHub, GitLab, Bitbucket Cloud, GitVerse, Gitee) fetches its feed page
by page up to the configured `MaxPages` limit (default `10`) and stops early when the API reports no
next page. Release feeds request 20 items per page (Bitbucket Cloud: 20 tags and 100 downloads per
page). Providers skip drafts/upcoming releases. Releases are ordered by Semantic Version, not by
publication date. The OwnHub source requests the middleware's single `/versions` list (no
pagination). See [providers.md](providers.md) for endpoints, authentication headers, option names
and provider-specific limitations.

## Versioning and tag rules

A release tag is handled as follows:

1. If the tag starts with `TagPrefix` (case-insensitive), the prefix is removed.
2. The remainder must parse as Semantic Version 2.0.0 (optional leading `v`/`V` is accepted).
   Tags that are not valid after step 1 are ignored.

Examples with `TagPrefix: "myapp-"`:

| Tag | Parsed version | Result |
|---|---|---|
| `myapp-1.2.0` | `1.2.0` | considered |
| `myapp-v1.2.0` | `1.2.0` | considered |
| `other-app-9.0.0` | — | ignored (not valid SemVer after stripping) |
| `1.2.0` | `1.2.0` | considered (prefix is optional!) |

> **Shared repository warning:** an unprefixed tag such as `1.2.0` is valid SemVer and will be
> considered by *every* application that reads the same release repository. In a shared release
> repository give every application a unique `TagPrefix` (and `AssetPrefix`) and never push
> unprefixed version tags.

`CurrentVersion` is compared with the parsed release version:
`1.0.0-alpha < 1.0.0-alpha.1 < 1.0.0-beta < 1.0.0-rc.1 < 1.0.0`. Build metadata (`+...`) is ignored
during comparison.

## Platform RID detection

When `Rid` is empty and the application runs on Windows, the updater maps the architecture of the
current process to a RID:

| `RuntimeInformation.ProcessArchitecture` | Resolved RID |
|---|---|
| `X64` | `win-x64` |
| `X86` | `win-x86` |
| `Arm64` | `win-arm64` |
| `Arm` | `win-arm` |
| anything else / non-Windows OS | `""` (no RID filtering) |

Note that the **process** architecture is used, not the OS architecture: a 32-bit build running on
64-bit Windows resolves to `win-x86`. Set `Rid` explicitly to pin a specific value.

### Asset selection

- Only assets whose name starts with `AssetPrefix` are candidates.
- When a RID is resolved, `CheckForUpdatesAsync` reports an update only if a candidate asset name
  **contains** the RID (case-insensitive). Otherwise the check returns `IsUpdateAvailable == false`
  with a message such as
  `Update available: myapp-1.2.0, but no asset matches prefix 'myapp' and RID 'win-x64'.`
- `DownloadLatestAsync` / `DownloadAsync` prefer an asset containing the RID; if none exists they
  fall back to the first asset matching `AssetPrefix`.
- Recommended asset naming: `<assetPrefix>-<version>-<rid>.zip`, e.g.
  `myapp-1.2.0-win-x64.zip`.

## Download and installation

- `DownloadLatestAsync(destinationFilePath, progress, cancellationToken)` downloads the newest
  release regardless of `CurrentVersion`; `DownloadAsync(version, ...)` downloads a specific
  tag/version.
- On success both methods populate `DownloadResult.Update` with the `DownloadedUpdate` that was
  downloaded (`Release`, `Asset` and `FilePath`), ready to pass to `InstallAsync(update, restart)`.
- If `destinationFilePath` is `null`, the file is saved as
  `%TEMP%\<asset name>`.
- SHA-256 verification is performed when the source provides a hash. Release providers do not
  expose asset hashes (`sha256` is supported in the [manifest source](manifest-source.md)).
- `WindowsUpdateInstaller`:
  - `.zip` assets are extracted into a staging directory; other assets are copied as a single file.
  - The installer waits until no process with the name of the main executable exists, then copies
    the staged files over `ApplicationDirectory`. Existing files are overwritten; files that are not
    present in the archive are not deleted.
  - With restart enabled, a detached helper started through `cmd.exe` (`ComSpec`, `/d /c`) waits for
    the process to exit and starts the main executable again. The application executable does not
    need to understand `/c` arguments, and `%` characters in paths/executable names are escaped in
    the helper script.
  - `InstallAsync` must be called from a process **other than** the application being updated. If
    the application calls it on itself, it waits for its own process to exit and never completes.
    Use a separate updater helper or schedule a detached helper script as the sample does.
  - The library does not request elevation. The application directory must be writable by the
    current user.

## Manual registration and code-first configuration

Register the provider extension method from its namespace (`using AppUp.GitHub;` for GitHub):

```csharp
services.AddAppUp(o =>
{
    o.CurrentVersion = "1.2.0";
    o.TagPrefix = "myapp-";
    o.AssetPrefix = "myapp";
    o.Source.Kind = "GitHub";
    o.Source.TimeoutSeconds = 30;
});
services.AddAppUpGitHub(github =>
{
    github.Owner = "octocat";
    github.Repository = "MyApp";
    github.TokenEnvironmentVariable = "APPUP_GITHUB_TOKEN";
    github.TimeoutSeconds = 30;
});
```

Or without DI:

```csharp
var options = new UpdaterOptions
{
    CurrentVersion = "1.2.0",
    TagPrefix = "myapp-",
    AssetPrefix = "myapp",
};

using IUpdater updater = new Updater(
    new GitHubUpdateSource(new GitHubUpdateOptions
    {
        Owner = "octocat",
        Repository = "MyApp",
        TokenEnvironmentVariable = "APPUP_GITHUB_TOKEN",
    }),
    new WindowsUpdateInstaller(options),
    options);
```

## Authentication

| Repository visibility | Runtime token needed? | CI token needed? |
|---|---|---|
| Public GitHub release repository | No | Fine-grained PAT with `Contents: Read and write` on the release repository, stored as an Actions secret (`RELEASE_REPO_TOKEN`) |
| Private GitHub release repository | Yes — env var named by `TokenEnvironmentVariable` (e.g. `APPUP_GITHUB_TOKEN`) with `Contents: Read-only` | Same PAT type with `Contents: Read and write` on the release repository |

The same token-from-environment pattern is available in each provider package (`GITLAB_TOKEN`,
`BITBUCKET_TOKEN`, `GITVERSE_TOKEN`, `GITEE_TOKEN` by default); see [providers.md](providers.md)
for provider-specific authentication details.

Never commit tokens to the repository and avoid baking them into published application packages: a
token shipped in an application can be extracted by users. Prefer a public release repository with
artifact-only updates over embedding a token for a private repository.

If you use the optional mirror of releases into the application repository itself, the workflow can
use the built-in `${{ github.token }}` with `permissions: contents: write` — no PAT is needed for
that step.
