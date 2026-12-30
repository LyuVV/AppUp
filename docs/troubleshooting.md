# Troubleshooting

This page lists common problems and how to diagnose them. All runtime errors from the library are
returned in result objects rather than thrown:

- `UpdateCheckResult`: `Succeeded`, `Message`, `LatestRelease`, `IsUpdateAvailable`
- `DownloadResult`: `Succeeded`, `Error`
- `InstallResult`: `Succeeded`, `Message`

Enable debug logging (`LogLevel.Debug`) to see what the source fetched.

## Update check fails (`Succeeded == false`)

### `No update source provider is registered for kind '...'`

The provider package for `Updater:Source:Kind` is not registered. Set `Kind` to a supported value
and register the matching package after `AddAppUp`, for example:

- `GitHub` → `dotnet add package AppUp.GitHub`, then `services.AddAppUpGitHub(configuration);`
- `GitLab` → `dotnet add package AppUp.GitLab`, then `services.AddAppUpGitLab(configuration);`
- `Bitbucket` → `dotnet add package AppUp.Bitbucket`, then `services.AddAppUpBitbucket(configuration);`
- `GitVerse` → `dotnet add package AppUp.GitVerse`, then `services.AddAppUpGitVerse(configuration);`
- `Gitee` → `dotnet add package AppUp.Gitee`, then `services.AddAppUpGitee(configuration);`
- `OwnHub` → `dotnet add package AppUp.OwnHub`, then `services.AddAppUpOwnHub(configuration);`
- `Manifest` → built in; set `Source:ManifestUrl`.

See [providers.md](providers.md) for configuration keys and token environment variables.

### `... request failed with status 401 (Unauthorized)`

The token sent to the provider API is invalid, expired, or has no access. Each provider has its
own default environment variable: `GITHUB_TOKEN`, `GITLAB_TOKEN`, `BITBUCKET_TOKEN`,
`GITVERSE_TOKEN` or `GITEE_TOKEN`. Provider packages use `Token` first and then the environment
variable named by `TokenEnvironmentVariable`. Use an application-specific variable (for example
`APPUP_GITHUB_TOKEN`) to avoid unrelated shell tokens.

### `GitHub Releases request failed with status 401 (Unauthorized) ... Bad credentials`

The token sent to the GitHub API is invalid, expired, or has no access.

Runtime checks:

1. Is the repository private? If yes, a token is required; if public, no token is needed.
2. Does `GitHubUpdateOptions.Token` (configuration key `Updater:Source:Token`) or the environment
   variable named by `TokenEnvironmentVariable` contain a valid, non-expired token?
3. Remember that a **empty/invalid** value produces the same `Bad credentials` error. The default
   variable name is `GITHUB_TOKEN`, which may hold an unrelated token from another tool or shell.
   Use a dedicated name such as `APPUP_GITHUB_TOKEN` in `appsettings.json` and export it for the
   application.
4. Verify a token manually:

   ```powershell
   $env:GH_TOKEN = 'github_pat_...'
   gh api "repos/OWNER/REPO/releases?per_page=20"
   ```

   Then clear `$env:GH_TOKEN` if you do not want it to affect other commands.

### `GitHub Releases request failed with status 404 (Not Found)`

- `Owner` or `Repository` in `GitHubUpdateOptions` (`Updater:Source:Owner`,
  `Updater:Source:Repository`) is wrong (they must name the release repository, not the
  application repository if they differ).
- The repository is private and no valid token offering access was sent.
- The repository name has a typo or the token is fine-grained and does not include this repository.

### `No applicable release was found.`

No release could be considered a candidate:

- No releases have been published yet (drafts are ignored).
- Release tags are not valid SemVer 2.0.0 after stripping `TagPrefix`
  (`myapp-1.2.0` is fine; `release-1.2.0` with `TagPrefix: "myapp-"` is not).
- `TagPrefix` does not match the actual tags (case-insensitive comparison).
- The only newer releases are marked as pre-release and `IncludePrereleases` is `false`.
- The repository has more releases than the provider fetches: each provider stops after `MaxPages`
  pages (default `10`; 20 releases per page for GitHub/GitLab/GitVerse/Gitee, 20 tags and 100
  downloads per page for Bitbucket Cloud). Increase `MaxPages` if the feed is larger, or keep the
  latest releases of each application within the fetched window.

### `GitHub Releases request failed with status 403 (Forbidden)`

Usually a rate limit on an unauthenticated request or a token without permission for a private
repository. Authenticate with a token that can read the repository contents. Authenticated API
requests have a much higher rate limit.

The same status rules apply to the other provider packages: their error prefixes are
`GitLab Releases request failed`, `Bitbucket tags request failed`,
`Bitbucket downloads request failed`, `GitVerse Releases request failed` and
`Gitee Releases request failed`.

## An update exists, but the application says it is up to date

Check `UpdateCheckResult.Message`; it explains the reason.

### `Update available: <tag>, but no asset matches prefix '<prefix>' and RID '<rid>'.`

The release exists and is newer, but no asset is suitable for this platform:

- Asset names must start with `AssetPrefix` (case-insensitive), e.g. `myapp`.
- When a RID is resolved, the asset name must contain it, e.g. `win-x64`. The full recommended name
  is `myapp-1.2.0-win-x64.zip`.
- The RID comes from the running process architecture on Windows:

  | Process architecture | RID |
  |---|---|
  | x64 | `win-x64` |
  | x86 | `win-x86` |
  | Arm64 | `win-arm64` |
  | Arm | `win-arm` |

  A 32-bit build running on 64-bit Windows resolves to `win-x86`. If the workflow only publishes
  `win-x64`, the app will report no suitable asset. Either publish all required RIDs or pin
  `Rid` explicitly in `appsettings.json` to test one platform.
- Check the actual asset names:

  ```
  gh release view <tag> --repo OWNER/REPO --json assets --jq '.assets[].name'
  ```

### Up to date even though a newer release exists

- The published `appsettings.json` still contains an old `CurrentVersion`. CI must rewrite
  `CurrentVersion` in the published output (the workflows in this documentation use a regex replace
  on `publish-<rid>/appsettings.json`), or the application must set `CurrentVersion` from its
  assembly version.
- The newer tag is not SemVer-sorted after the old one (SemVer, not `PublishedAt`, is used to choose
  the latest release).
- The release is marked as pre-release and `IncludePrereleases` is `false`.
- If the release is in a shared repository, confirm `TagPrefix`/`AssetPrefix` belong to this
  application and the tag is prefixed. See the shared release repository guide.

## Workflow and publishing issues

### `gh release create` fails with `HTTP 401: Bad credentials`

The `GH_TOKEN` passed to `gh` is missing or invalid. In the workflows:

- The secret `RELEASE_REPO_TOKEN` must exist in the application repository under **Settings →
  Secrets and variables → Actions → Repository secrets**. A repository variable is not a secret. An
  environment secret is only available when the job declares the same `environment:`.
- The secret value must be the full token without spaces/newlines.
- The token may have expired. Fine-grained PATs expire; regenerate the token and update the secret.
- The token must have **Contents: Read and write** on the release repository.
- The workflow must fail when this happens. The release step in the guides throws an error if
  upload also fails, so the job turns red and the log names the repository, instead of reporting
  success while no release was created.

### `HTTP 403: Resource not accessible by personal access token` when running `gh workflow run` locally

Your local `gh` authentication is a fine-grained token without **Actions: Read and write** on the
repository. Options:

- Push a tag (`git tag ... && git push origin ...`) to trigger the workflow;
- trigger the workflow from the Actions tab in the browser;
- update the token used by `gh` to allow Actions write on the repository.

### `HTTP 422: Validation Failed` / release already exists

The release for this tag already exists. The workflows in these guides handle it by running
`gh release upload <tag> <files> --repo ... --clobber` after `gh release create` fails. If you run
commands manually, use the same fallback or delete/move the release first.

### Workflow run is green, but the release is missing

- Look at the log of the publish step. Earlier workflow versions silently continued after a failed
  `gh release create`; the current examples throw when the upload fallback also fails.
- Check which repository received the release (`gh release list --repo OWNER/REPO`). If you publish
  to a shared release repository, confirm the `Publish-Release -Repository '...'` line names it.
- Path filters and tag patterns matter: the workflow triggers on `myapp-*`; a tag named `v1.0.0`
  will not trigger it unless the pattern is updated.

### The zip is missing files or has a wrong structure

- `appsettings.json` must be in the publish output:

  ```xml
  <ItemGroup>
    <None Update="appsettings.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </None>
  </ItemGroup>
  ```

- Publish with `-o "publish-$rid"` and zip the contents with `Compress-Archive -Path "publish-$rid/*"`.
  Files must be at the root of the archive; the installer extracts the archive into the application
  directory. Do not compress the containing folder itself.

### `dotnet publish` fails in CI

- Check the project path in the workflow (`MyApp.csproj` in the examples).
- Ensure the project targets a .NET version supported by the installed SDK (`setup-dotnet` sets
  `10.0.x` in the examples; change it if your application targets another version).
- Add `--self-contained true` if the target machines do not have the .NET runtime installed.

## Installation and restart issues

### The update installs but the application does not restart

The restart helper waits for the process named after `MainExecutablePath` (the `.exe` file name)
to exit, then starts it again:

- Run the executable directly (`.\AppUp.Sample.exe`), not through `dotnet AppUp.Sample.dll`: in
  the latter case the process name is `dotnet.exe`, not your executable name.
- `AutoRestart` must be `true` (default), and `InstallAsync` must be called with restart enabled.
- The application must actually exit after scheduling the update; a helper script running in the
  background can wait for it (see `ScheduleApply` in AppUp.Sample).

### `InstallAsync` / `UpdateAsync` hangs or never installs

`InstallAsync` waits for the process with the main executable name to exit before copying files.
If the application calls it on itself, it waits for its own process forever. Run installation from
a separate updater process, or schedule a detached helper and exit — the sample pattern:

1. Download with `updater.DownloadLatestAsync()`.
2. Extract the archive to a temporary staging directory.
3. Start a detached `cmd` helper that waits for the process to exit with `tasklist`, copies the
   staged files into the application directory and starts the executable again.
4. Exit the application.

### `Install failed` / access denied

- The application directory must be writable by the current user. Installing into `Program Files`
  requires administrator rights; the library does not trigger elevation.
- Close other instances of the application and any process locking files in the directory.
- The installer overwrites existing files with files from the archive; files that are not present in
  the archive are left in place.
- `ApplicationDirectory`/`MainExecutablePath` (when set) must be absolute paths pointing to the real
  application directory and executable.
- Installation is Windows-only (`WindowsUpdateInstaller`). On other operating systems the library
  can check and download updates but does not provide a default installer.
