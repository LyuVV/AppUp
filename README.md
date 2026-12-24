# AppUp

[![CI](https://github.com/LyuVV/AppUp/actions/workflows/ci.yml/badge.svg)](https://github.com/LyuVV/AppUp/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/AppUp.svg)](https://www.nuget.org/packages/AppUp/)

![AppUp icon](icon.png)

A .NET library for checking whether an application update is available, downloading it and installing it.
Updates are published either as GitHub Releases or as a version manifest served over HTTP(S).

## Features

- Version sources: **GitHub Releases** (REST API) and **URL version manifests**.
- Changelog between the installed and the latest version via `GetChangelogAsync`, with a dependency-free plain-text formatter for simple dialogs.
- Strict Semantic Versioning 2.0.0 comparison (supports `v`/`V` tag prefixes, pre-releases and build metadata).
- Shared-repository support: releases are filtered by an application-specific **tag prefix**
  (e.g. `myapp-1.2.0`), so one repository can serve many applications.
- Asset selection by **name prefix** and optional **platform (RID)** hint (e.g. `win-x64`).
- Download with **SHA-256 verification** and progress reporting.
- Windows installation from a zip archive (or a single file) with optional automatic restart via a detached helper.
- Optional GitHub token support from options or the `GITHUB_TOKEN` environment variable (private repositories).
- No third-party dependencies beyond the official `Microsoft.Extensions.*` packages.
- A sample console application is maintained in the separate [AppUp.Sample](https://github.com/LyuVV/AppUp.Sample) repository.

## Installation

```
dotnet add package AppUp
```

## Documentation

Step-by-step guides for configuring repositories, release feeds and CI/CD are in the
[docs](https://github.com/LyuVV/AppUp/blob/main/docs/README.md) folder:

- [Documentation index](https://github.com/LyuVV/AppUp/blob/main/docs/README.md) — choosing a scenario and how AppUp works.
- [Configuration reference](https://github.com/LyuVV/AppUp/blob/main/docs/configuration.md) — all `Updater` options, version/asset naming rules, RID auto-detection and authentication.
- [Releases in the application repository](https://github.com/LyuVV/AppUp/blob/main/docs/own-repository.md) — simplest setup: one repository holds source and releases.
- [Releases in a shared release repository](https://github.com/LyuVV/AppUp/blob/main/docs/shared-release-repository.md) — separate/external release repository, tokens and publishing via `RELEASE_REPO_TOKEN`.
- [HTTP manifest source](https://github.com/LyuVV/AppUp/blob/main/docs/manifest-source.md) — serving a `latest.json` manifest from GitHub Pages or any static host.
- [Troubleshooting](https://github.com/LyuVV/AppUp/blob/main/docs/troubleshooting.md) — 401/403/422 errors, missing assets, install and restart issues.

## Getting started

### Registering the updater (DI)

```csharp
using AppUp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

ServiceCollection services = new();
IConfiguration configuration = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json")
    .Build();

services.AddLogging();
services.AddAppUp(configuration);

using ServiceProvider provider = services.BuildServiceProvider();
IUpdater updater = provider.GetRequiredService<IUpdater>();
```

Configuration (`appsettings.json`):

```json
{
  "Updater": {
    "CurrentVersion": "1.2.0",
    "TagPrefix": "myapp-",
    "AssetPrefix": "myapp",
    "Rid": "win-x64",
    "IncludePrereleases": false,
    "AutoRestart": true,
    "Source": {
      "Kind": "GitHub",
      "Owner": "octocat",
      "Repository": "Hello-World",
      "TokenEnvironmentVariable": "GITHUB_TOKEN",
      "TimeoutSeconds": 30
    }
  }
}
```

A code-first overload is also available: `services.AddAppUp(o => { ... })`.

### Checking for updates

```csharp
UpdateCheckResult result = await updater.CheckForUpdatesAsync();

if (result.IsUpdateAvailable)
{
    Console.WriteLine($"Update {result.LatestRelease!.TagName} is available.");
    Console.WriteLine(result.LatestRelease.Body);
}
```

`UpdateCheckResult` exposes `Succeeded`, `CurrentVersion`, `LatestRelease`, `IsUpdateAvailable` and `Message`.
Transport and API failures do not throw; they are returned as `Succeeded == false` with the error in `Message`.

### Showing the changelog

`GetChangelogAsync()` returns release notes for every applicable release newer than `CurrentVersion`
up to the latest one, ordered from newest to oldest. It honours `TagPrefix` and `IncludePrereleases`:

```csharp
ChangelogResult changelog = await updater.GetChangelogAsync();

if (changelog.Succeeded)
{
    foreach (ChangelogEntry entry in changelog.Entries)
    {
        Console.WriteLine($"{entry.Version}: {ChangelogFormatter.ToPlainText(entry.Notes)}");
    }
}
```

`ChangelogEntry` exposes the parsed `Version`, the raw `Notes`, the original `Release` and its
metadata. `ChangelogFormatter.ToPlainText()` removes common Markdown markers when a simple dialog
cannot render Markdown. Source failures are returned as `Succeeded == false` with the error in `Error`.

### Downloading and installing

```csharp
DownloadResult download = await updater.DownloadLatestAsync();
if (!download.Succeeded)
{
    Console.WriteLine(download.Error);
    return;
}

Console.WriteLine($"Downloaded to {download.FilePath}");

// On success download.Update carries the selected ReleaseInfo, ReleaseAsset and FilePath.
DownloadedUpdate update = download.Update!;
InstallResult install = await updater.InstallAsync(update, restart: false);
```

`DownloadLatestAsync` and `DownloadAsync(version)` populate `DownloadResult.Update` on success with
the release and the asset that were actually downloaded, so `InstallAsync(update, restart)` can be
called in a separate step without repeating the selection logic. The result also has a
`DownloadResult.Success(DownloadedUpdate)` factory for custom sources.

To download, install and optionally restart the application in one call, use `UpdateAsync()`.
For finer control the pipeline is exposed separately: `DownloadLatestAsync`, `DownloadAsync(version)`
and `InstallAsync(update, restart)`.

> Note: `InstallAsync` waits for the running application to exit before replacing files, so it must be
> invoked from a process other than the application being updated (a dedicated updater helper).

### URL manifest source

Set `Source:Kind` to `Manifest` and provide `Source:ManifestUrl`. The manifest is a small JSON document:

```json
{
  "version": "1.2.0",
  "name": "App 1.2.0",
  "notes": "Release notes.",
  "prerelease": false,
  "publishedAt": "2026-09-15T14:24:34Z",
  "assets": [
    {
      "name": "myapp-1.2.0-win-x64.zip",
      "url": "https://example.com/downloads/myapp-1.2.0-win-x64.zip",
      "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
      "contentType": "application/zip",
      "size": 123456
    }
  ]
}
```

### Manual instantiation

```csharp
var options = new UpdaterOptions
{
    CurrentVersion = "1.2.0",
    TagPrefix = "myapp-",
    AssetPrefix = "myapp",
    Rid = "win-x64",
    Source = new UpdateSourceOptions
    {
        Kind = UpdateSourceKind.GitHub,
        Owner = "octocat",
        Repository = "myapp",
    },
};

using IUpdater updater = new Updater(
    new GitHubUpdateSource(options.Source),
    new WindowsUpdateInstaller(options));
```

To authenticate private repositories, set `Source.Token` or export `GITHUB_TOKEN` in the environment.

## Version semantics

Tags are parsed as SemVer 2.0.0. With a tag prefix configured, only tags starting with the prefix are
considered and the prefix is stripped before parsing (e.g. `myapp-2.0.0` -> `2.0.0`).
A numeric pre-release identifier has lower precedence than an alphanumeric one, and build metadata is
ignored during comparison:

```
1.0.0-alpha < 1.0.0-alpha.1 < 1.0.0-alpha.beta < 1.0.0-beta < 1.0.0-rc.1 < 1.0.0
```

## Sample

A runnable sample console application lives in the separate repository
[github.com/LyuVV/AppUp.Sample](https://github.com/LyuVV/AppUp.Sample). It demonstrates all the
actions of the library and includes a GitHub Actions workflow that publishes releases to a shared release
repository. See also the [shared release repository guide](https://github.com/LyuVV/AppUp/blob/main/docs/shared-release-repository.md).

## Build and test

```
dotnet build AppUp.sln -c Release
dotnet test AppUp.sln -c Release
```

## License

MIT.