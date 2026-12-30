# AppUp documentation

AppUp is a .NET library that checks for a newer version of an application, downloads the matching
archive and installs it. Versions are read from **GitHub Releases** (separate `AppUp.GitHub`
package), **GitLab**, **Bitbucket Cloud**, **GitVerse**, **Gitee**, an **OwnHub middleware** API
(`AppUp.OwnHub`) — each provider in its own package — or from an **HTTP version manifest** built
into the core `AppUp` package.

This folder contains step-by-step guides for configuring application repositories, release
repositories and CI/CD.

## Choose a scenario

| Scenario | Where releases live | When to use |
|---|---|---|
| [Releases in the application repository](own-repository.md) | The application's own GitHub repository | One application per repository; simplest setup |
| [Releases in a shared release repository](shared-release-repository.md) | A separate (possibly external) GitHub repository | Application source is private while releases are public, or one repository serves several applications. This is how [AppUp.Sample](https://github.com/LyuVV/AppUp.Sample) is set up |
| [HTTP manifest source](manifest-source.md) | Any HTTP(S) server (GitHub Pages, CDN, static hosting) | Releases are not hosted on GitHub Releases, or you want full control over the update feed |
| [OwnHub middleware](ownhub-middleware.md) | Local file system of an ASP.NET Core host you run | You want an embedded release API with uploads, version lists, changelogs and asset downloads |
| [OwnHub client](ownhub-client.md) | An OwnHub middleware host | You host the release API with `AppUp.OwnHubMiddleware` and want the typed `AppUp.OwnHub` provider |

Supporting pages:

- [Configuration reference](configuration.md) — `appsettings.json` options, version and asset
  naming, RID detection, authentication.
- [Update providers](providers.md) — provider packages, options, endpoints, tokens and limitations.
- [Troubleshooting](troubleshooting.md) — `401`/`403`/`422` errors, missing assets, installation and
  restart issues.

## How AppUp works

1. **Check.** `IUpdater.CheckForUpdatesAsync` loads the releases advertised by the source, ignores
   drafts, applies the tag prefix and pre-release rules, and picks the highest Semantic Version. If
   that version is newer than `CurrentVersion` and has an asset matching `AssetPrefix` and the
   platform RID, the check reports `IsUpdateAvailable == true`.
2. **Download.** `DownloadLatestAsync` (or `DownloadAsync(version)`) selects the asset and downloads
   it to a local file. The destination defaults to `%TEMP%\<asset name>`. A SHA-256 hash is verified
   when the source provides one (manifest assets).
3. **Install.** `WindowsUpdateInstaller` extracts a `.zip` (or copies a single file) into a staging
   directory, waits for the application process to exit, copies the files into the application
   directory and optionally restarts the application through a detached helper.

Because a running executable cannot safely replace its own files, installation must happen in a
process other than the application being updated: either a dedicated updater process, or a detached
helper script scheduled by the application (the sample uses the second approach — see
`ScheduleApply` in [AppUp.Sample/Program.cs](https://github.com/LyuVV/AppUp.Sample/blob/main/src/AppUp.Sample/Program.cs)).

## Requirements

- .NET 8.0 or later to use the library; the sample targets .NET 10.0.
- Windows for the built-in installer and RID auto-detection (`win-x64`, `win-x86`, `win-arm64`,
  `win-arm`). On other platforms `Rid` resolves to an empty string.
- A GitHub repository with Releases (with `AppUp.GitHub`), another supported release host, an
  OwnHub middleware host (with `AppUp.OwnHub`), or any HTTPS host for a manifest.

## Quick start

1. Add the package to your project:

   ```
   dotnet add package AppUp
   dotnet add package AppUp.GitHub
   ```

2. Configure the `Updater` section in `appsettings.json` (full reference:
   [configuration.md](configuration.md)):

   ```json
   {
     "Updater": {
       "CurrentVersion": "1.0.0",
       "TagPrefix": "myapp-",
       "AssetPrefix": "myapp",
       "Source": {
         "Kind": "GitHub",
         "Owner": "octocat",
         "Repository": "MyApp",
         "TokenEnvironmentVariable": "APPUP_GITHUB_TOKEN"
       }
     }
   }
   ```

3. Register the library and check for updates:

   ```csharp
   using AppUp;
   using AppUp.GitHub;

   services.AddAppUp(configuration);
   services.AddAppUpGitHub(configuration);
   // ...
   IUpdater updater = provider.GetRequiredService<IUpdater>();
   UpdateCheckResult result = await updater.CheckForUpdatesAsync();
   ```

4. Pick a scenario above and follow its repository and CI/CD instructions.

## Related links

- [AppUp repository](https://github.com/LyuVV/AppUp)
- [AppUp on NuGet](https://www.nuget.org/packages/AppUp)
- [Provider packages](providers.md)
- [AppUp.Sample](https://github.com/LyuVV/AppUp.Sample) — complete working sample with CI/CD
