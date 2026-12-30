# Releases in a shared (external) release repository

**Scenario:** releases are published to a dedicated repository that is separate from the
application's source repository. This is useful when:

- the source repository is private but releases should be public without shipping a token to users;
- several applications share one release feed, each using its own tag and asset prefix;
- a release repository is managed independently of the application source.

This is exactly how [AppUp.Sample](https://github.com/LyuVV/AppUp.Sample) works: the sample source
repository publishes releases to the public `LyuVV/TestAppReleases` repository (and mirrors them
into its own repository).

## How it fits together

```
myorg/MyApp (application repository, can be private)
├── source code + .github/workflows/publish-release.yml
├── secret: RELEASE_REPO_TOKEN (fine-grained PAT, Contents: Read and write on the release repo)
└── Releases (optional mirror, uses the built-in github.token)

myorg/app-releases (release repository, public recommended)
└── Releases
    ├── tag myapp-1.2.0   →  myapp-1.2.0-win-x64.zip, myapp-1.2.0-win-x86.zip
    ├── tag otherapp-3.4.0 →  otherapp-3.4.0-win-x64.zip
    └── tag myapp-1.1.0   →  myapp-1.1.0-win-x64.zip
```

The application at runtime reads only the release repository:

```json
"Source": {
  "Kind": "GitHub",
  "Owner": "myorg",
  "Repository": "app-releases"
}
```

## Step 1 — Create the release repository

1. Create a repository on GitHub, e.g. `myorg/app-releases`.
2. Recommended visibility: **Public**. Then end users need no token at runtime, and releases can
   be consumed by anyone. The repository does not need any source code, only Releases.
3. If the release repository must be private, the running application will need a token — see
   [Runtime access to a private release repository](#runtime-access-to-a-private-release-repository).

## Step 2 — Configure the application repository

1. Open the application repository → **Settings → Actions → General → Workflow permissions** and
   enable **Read and write permissions** if you want the workflow to mirror releases into the
   application repository (optional).
2. Open **Settings → Secrets and variables → Actions**, tab **Secrets**, section **Repository
   secrets** → **New repository secret**:
   - Name: `RELEASE_REPO_TOKEN`
   - Value: the token created in Step 3.

   The secret must be a **Repository secret** (not a variable and not only an environment secret
   unless the job declares a matching `environment:`). The workflow reads
   `${{ secrets.RELEASE_REPO_TOKEN }}`.

## Step 3 — Create the release token (fine-grained PAT)

The workflow needs permission to create releases in `myorg/app-releases`:

1. On GitHub open **Settings → Developer settings → Personal access tokens → Fine-grained
   tokens → Generate new token**.
2. **Resource owner:** the account or organization that owns `app-releases`.
3. **Repository access:** Only select repositories → `myorg/app-releases`.
4. **Repository permissions:**
   - **Contents: Read and write** (required to create releases and upload assets)
   - **Metadata: Read-only** (added automatically)
   - Actions permission is not required for publishing releases from another repository.
5. **Expiration:** set a date and remember it. When the token expires, workflow runs fail with
   `401 Bad credentials` / `HTTP 401`.
6. Generate and copy the token, then paste it into the `RELEASE_REPO_TOKEN` secret in the
   application repository (Step 2).

Notes:

- An organization may require approval for fine-grained tokens; the token owner must have write
  access to the release repository.
- A classic PAT with the `repo` scope also works (or `public_repo` for a public release
  repository), but fine-grained tokens limited to the release repository are safer.
- Keep the token value free of surrounding spaces or newlines; GitHub masks it in logs, but an
  incorrect value still fails with `401 Bad credentials`.

## Step 4 — Configure the application

Install the packages and configure `appsettings.json`:

```
dotnet add package AppUp
dotnet add package AppUp.GitHub
```

Register both in the service collection (`services.AddAppUp(configuration);` and
`services.AddAppUpGitHub(configuration);`).

```json
{
  "Updater": {
    "CurrentVersion": "1.0.0",
    "TagPrefix": "myapp-",
    "AssetPrefix": "myapp",
    "IncludePrereleases": false,
    "AutoRestart": true,
    "Source": {
      "Kind": "GitHub",
      "Owner": "myorg",
      "Repository": "app-releases",
      "TokenEnvironmentVariable": "APPUP_GITHUB_TOKEN",
      "TimeoutSeconds": 30
    }
  }
}
```

`Rid` is auto-detected from the process architecture on Windows; set it explicitly if you need a
fixed value.

If the release repository is public, `APPUP_GITHUB_TOKEN` can stay unset — the library simply
sends no Authorization header. For a private release repository see
[below](#runtime-access-to-a-private-release-repository).

## Step 5 — Add the publish workflow

Create `.github/workflows/publish-release.yml` in the application repository. Replace
`MyApp.csproj`, `myapp`, `myorg/app-releases`, titles and the RID list with your values:

```yaml
name: Publish app release

on:
  workflow_dispatch:
    inputs:
      version:
        description: 'Version to publish, e.g. 1.2.0'
        required: true
  push:
    tags:
      - 'myapp-*'

permissions:
  contents: write

jobs:
  publish:
    runs-on: windows-latest
    steps:
      - name: Resolve version
        id: version
        shell: pwsh
        run: |
          if ('${{ github.event_name }}' -eq 'push') {
            $v = '${{ github.ref_name }}'
            if ($v -like 'myapp-*') { $v = $v.Substring('myapp-'.Length) }
          }
          else {
            $v = '${{ inputs.version }}'
          }
          $v = $v.TrimStart('v').Trim()
          "version=$v" | Out-File -FilePath $env:GITHUB_OUTPUT -Append

      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0.x'

      - name: Publish and package per RID
        id: package
        shell: pwsh
        run: |
          $version = '${{ steps.version.outputs.version }}'
          $archives = @()
          foreach ($rid in @('win-x64', 'win-x86')) {
            dotnet publish MyApp.csproj -c Release -r $rid -o "publish-$rid"
            if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $rid" }

            $settingsPath = "publish-$rid/appsettings.json"
            $settings = Get-Content -Path $settingsPath -Raw
            $settings = $settings -replace '"CurrentVersion"\s*:\s*"[^"]*"', "`"CurrentVersion`": `"$version`""
            Set-Content -Path $settingsPath -Value $settings -NoNewline -Encoding UTF8

            $zip = "myapp-$version-$rid.zip"
            Compress-Archive -Path "publish-$rid/*" -DestinationPath $zip -Force
            $archives += $zip
          }
          "archives=$($archives -join ' ')" | Out-File -FilePath $env:GITHUB_OUTPUT -Append

      - name: Publish release
        shell: pwsh
        env:
          RELEASE_REPO_TOKEN: ${{ secrets.RELEASE_REPO_TOKEN }}
        run: |
          $version = '${{ steps.version.outputs.version }}'
          $tag = "myapp-$version"
          $artifacts = @('${{ steps.package.outputs.archives }}'.Split(' '))
          $ErrorActionPreference = 'Stop'

          function Publish-Release {
            param([string]$Repository, [string]$Token)

            $env:GH_TOKEN = $Token
            gh release create $tag @artifacts `
              --repo $Repository `
              --title "MyApp $version" `
              --notes "Release $version."
            if ($LASTEXITCODE -ne 0) {
              gh release upload $tag @artifacts --repo $Repository --clobber
              if ($LASTEXITCODE -ne 0) {
                throw "Failed to publish release $tag to $Repository (check the token permissions and expiry)."
              }
            }
          }

          # Shared release repository (RELEASE_REPO_TOKEN secret).
          Publish-Release -Repository 'myorg/app-releases' -Token $env:RELEASE_REPO_TOKEN

          # Optional: mirror the same release into this application repository (built-in token).
          Publish-Release -Repository '${{ github.repository }}' -Token '${{ github.token }}'
```

How the release step works:

- `gh release create` creates the release and uploads all archives.
- If the release already exists (for example during a re-run), `create` fails and the script falls
  back to `gh release upload --clobber`, replacing the assets.
- If the upload fails too, the script throws, so a missing/expired token is reported as a failed
  run instead of silently skipping the release. The error message points to token permissions and
  expiry.
- The optional mirror to the application repository uses the built-in `${{ github.token }}`; it
  requires `permissions: contents: write` (already at the top of the workflow). Remove that call if
  you do not want releases in the source repository.
- Add `--self-contained true` to `dotnet publish` if target machines do not have the .NET runtime.

## Step 6 — Publish a release

Push the workflow, then tag and push:

```
git add .github/workflows/publish-release.yml
git commit -m "Publish releases to release repository"
git push origin main

git tag myapp-1.0.0
git push origin myapp-1.0.0
```

The tag triggers the workflow; the tag prefix is stripped to get the version (`myapp-1.0.0` →
`1.0.0`). You can also run **Actions → Publish app release → Run workflow** and enter the version.

To re-run the same version, push the tag again:

```
git push origin :refs/tags/myapp-1.0.0
git tag -f myapp-1.0.0
git push origin myapp-1.0.0
```

or use the manual workflow dispatch (assets are replaced with `--clobber`).

## Step 7 — Verify

```
gh release list --repo myorg/app-releases
gh release view myapp-1.0.0 --repo myorg/app-releases --json assets --jq '.assets[].name'
```

Expected assets:

```
myapp-1.0.0-win-x64.zip
myapp-1.0.0-win-x86.zip
```

Then run the application built from an older version. It should report an update for
`myapp-1.0.0`; accept it to download, install and restart into the new version.

If the workflow job is green but no release appears in the release repository, open the job log for
the `Publish release` step — the script fails loudly when `RELEASE_REPO_TOKEN` is missing, expired
or lacks `Contents: Read and write`.

## Multiple applications in one release repository

Use a unique prefix per application and never push unprefixed version tags there:

| Application | `TagPrefix` | `AssetPrefix` | Example tag | Example asset |
|---|---|---|---|---|
| App One | `appone-` | `appone` | `appone-2.1.0` | `appone-2.1.0-win-x64.zip` |
| App Two | `apptwo-` | `apptwo` | `apptwo-0.9.5` | `apptwo-0.9.5-win-x64.zip` |

Why prefixes must be unique: AppUp strips the configured `TagPrefix` when present and then requires
the remaining tag to be valid SemVer. Tags of other applications such as `apptwo-2.1.0` fail SemVer
parsing and are ignored, but an unprefixed tag like `2.1.0` is valid SemVer and would be considered
by every application reading the repository. Give each application a unique `TagPrefix` and
`AssetPrefix`.

Keep in mind:

- The updater fetches GitHub releases page by page (`per_page=20`) up to `MaxPages` pages (default
  `10`, i.e. 200 releases). With many applications in one repository, keep each application's
  latest releases well within that window or increase `MaxPages`.
- The release-notes body shown by the application (`LatestRelease.Body`) comes from the release
  `notes` / `--notes` argument.

## Runtime access to a private release repository

If the release repository is private, the running application must authenticate:

1. Create a fine-grained token with **Contents: Read-only** access to the release repository.
2. Provide it through the environment variable named in
   `GitHubUpdateOptions.TokenEnvironmentVariable` / `Updater:Source:TokenEnvironmentVariable`
   (for example `APPUP_GITHUB_TOKEN`):

   ```powershell
   $env:APPUP_GITHUB_TOKEN = "github_pat_..."
   ```

3. Do **not** commit the token or place it in the distributed `appsettings.json`: anyone with the
   application files can read it. For public distribution prefer a public release repository.

The workflow still uses a separate write token (`RELEASE_REPO_TOKEN`) with
`Contents: Read and write` to publish releases.
