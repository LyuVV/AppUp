# HTTP manifest source

**Scenario:** release metadata and archives are served from any HTTP(S) host (a static site, GitHub
Pages, a CDN, or your own server) instead of GitHub Releases. AppUp fetches a JSON manifest that
describes either the latest version or a list of releases for multi-version changelogs.

## How it works

1. AppUp sends a plain `GET` request to `Source.ManifestUrl` (no Authorization header is sent).
2. The manifest declares one version or an optional `releases` array with multiple versions; each release contains its downloadable assets.
3. The version is compared with `CurrentVersion` using Semantic Versioning 2.0.0; `prerelease: true`
   is skipped unless `IncludePrereleases` is enabled. `GetChangelogAsync()` uses the same release list to show every version between the installed and the latest one.
4. The asset is selected by `AssetPrefix` and the resolved `Rid` (auto-detected on Windows unless
   set explicitly), downloaded from its `url`, and verified against `sha256` when provided.
5. Installation works the same as for release providers such as GitHub Releases.

## Step 1 — Configure the application

```json
{
  "Updater": {
    "CurrentVersion": "1.0.0",
    "AssetPrefix": "myapp",
    "IncludePrereleases": false,
    "AutoRestart": true,
    "Source": {
      "Kind": "Manifest",
      "ManifestUrl": "https://myorg.github.io/myapp-releases/latest.json",
      "TimeoutSeconds": 30
    }
  }
}
```

Notes:

- `TagPrefix` is not required by the manifest source (versions are supplied directly), so leave
  it empty or omit it.
  The same versioning rules apply to every version listed in the manifest.
- `Owner`, `Repository`, `Token` and `TokenEnvironmentVariable` belong to provider packages such as
  `AppUp.GitHub` and are ignored by the built-in `Manifest` source.
  The manifest and assets must be reachable without authentication, or you can place them behind a
  CDN/URL that requires no extra headers. For signed URLs, generate a manifest whose asset URLs
  already contain the signature.
- `Rid` is auto-detected from the process architecture on Windows (`win-x64`, `win-x86`,
  `win-arm64`, `win-arm`). Set `Rid` explicitly to pin a platform.

## Step 2 — Manifest format

`latest.json`:

```json
{
  "version": "1.2.0",
  "name": "MyApp 1.2.0",
  "notes": "Release notes shown by the application.",
  "prerelease": false,
  "publishedAt": "2026-09-15T14:24:34Z",
  "assets": [
    {
      "name": "myapp-1.2.0-win-x64.zip",
      "url": "https://myorg.github.io/myapp-releases/myapp-1.2.0-win-x64.zip",
      "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
      "contentType": "application/zip",
      "size": 123456
    },
    {
      "name": "myapp-1.2.0-win-x86.zip",
      "url": "https://myorg.github.io/myapp-releases/myapp-1.2.0-win-x86.zip",
      "sha256": "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
      "contentType": "application/zip",
      "size": 120000
    }
  ]
}
```

| Field | Required | Description |
|---|---|---|
| `version` | yes | Version of the release as SemVer 2.0.0 (e.g. `1.2.0`). A leading `v` is accepted. |
| `name` | no | Human-readable release name. |
| `notes` | no | Release notes, exposed as `LatestRelease.Body`. |
| `prerelease` | no | Marks the version as a pre-release; skipped unless `IncludePrereleases` is true. Default `false`. |
| `publishedAt` | no | ISO 8601 publication timestamp. |
| `assets` | yes | List of downloadable files. |
| `assets[].name` | no | File name, used for `AssetPrefix`/RID selection. If omitted, derived from the last path segment of `url`. |
| `assets[].url` | yes | Absolute download URL. Entries without a URL are ignored. |
| `assets[].sha256` | no | Expected SHA-256 hash (hex). When set, the downloaded file is verified and deleted with a `SHA-256 mismatch` error if it does not match. |
| `assets[].contentType` | no | MIME type, informational. |
| `assets[].size` | no | Size in bytes, informational. |

### Multi-version manifest

To show a full changelog, replace the top-level release fields with a `releases` array. Each entry
uses the same fields as a single-release manifest (`version`, `name`, `notes`, `prerelease`,
`publishedAt`, `assets`). When `releases` is present and non-empty, it takes precedence over the
top-level fields; an empty array falls back to the top-level release.

```json
{
  "releases": [
    {
      "version": "1.3.0",
      "name": "MyApp 1.3.0",
      "notes": "Added the update changelog dialog.",
      "prerelease": false,
      "publishedAt": "2026-09-15T14:24:34Z",
      "assets": [
        {
          "name": "myapp-1.3.0-win-x64.zip",
          "url": "https://myorg.github.io/myapp-releases/myapp-1.3.0-win-x64.zip",
          "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
          "contentType": "application/zip",
          "size": 123456
        }
      ]
    },
    {
      "version": "1.2.0",
      "name": "MyApp 1.2.0",
      "notes": "Fixed restart handling.",
      "prerelease": false,
      "publishedAt": "2026-09-01T10:00:00Z",
      "assets": [
        {
          "name": "myapp-1.2.0-win-x64.zip",
          "url": "https://myorg.github.io/myapp-releases/myapp-1.2.0-win-x64.zip",
          "sha256": "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
          "contentType": "application/zip",
          "size": 120000
        }
      ]
    }
  ]
}
```

Keep enough older releases in the array to cover the versions users may update from. Every entry
must have a non-empty `version`; entries without it make the manifest invalid. `GetChangelogAsync()`
filters and orders the entries by Semantic Version.

Naming rules for `assets[].name` are the same as for GitHub Releases:
start with `AssetPrefix` and include the RID when one is resolved
(`myapp-1.2.0-win-x64.zip`). See
[configuration.md](configuration.md#asset-selection).

## Step 3 — Host the files

Any HTTPS static host works. For example, with GitHub Pages:

1. Create a repository (e.g. `myapp-releases`) and push `latest.json` and the archives to the
   branch/folder used by Pages (`docs/` is used below).
2. Open **Settings → Pages** and set **Source** to **GitHub Actions** (described below) or
   **Deploy from a branch** → branch `main`, folder `/docs`.
3. If deploying from a branch, the URL is typically
   `https://<owner>.github.io/<repository>/latest.json`.

Every asset URL in `latest.json` must point to the exact public URL of the uploaded archive (the
same host and path as the manifest).

## Step 4 — CI workflow (build, hash, manifest, deploy)

The following workflow builds the application per RID, rewrites `CurrentVersion`, computes SHA-256
hashes, generates `latest.json` and deploys everything to GitHub Pages. Replace `MyApp.csproj`,
`myapp`, `myorg/myapp-releases` (in `siteUrl`) and the RID list with your values.

```yaml
name: Publish manifest release

on:
  workflow_dispatch:
    inputs:
      version:
        description: 'Version to publish, e.g. 1.2.0'
        required: true
  push:
    tags:
      - 'v*'

permissions:
  contents: read
  pages: write
  id-token: write

concurrency:
  group: pages
  cancel-in-progress: false

jobs:
  build:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0.x'

      - name: Resolve version
        id: version
        shell: pwsh
        run: |
          $version = ''
          if ('${{ github.event_name }}' -eq 'push') {
            $version = '${{ github.ref_name }}'.TrimStart('v')
          }
          else {
            $version = '${{ inputs.version }}'.TrimStart('v').Trim()
          }
          "version=$version" | Out-File -FilePath $env:GITHUB_OUTPUT -Append

      - name: Build and generate manifest
        shell: pwsh
        run: |
          $version = '${{ steps.version.outputs.version }}'
          $siteUrl = 'https://myorg.github.io/myapp-releases'
          New-Item -ItemType Directory -Path site -Force | Out-Null
          $assets = @()

          foreach ($rid in @('win-x64', 'win-x86')) {
            dotnet publish MyApp.csproj -c Release -r $rid -o "publish-$rid"
            if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $rid" }

            $settingsPath = "publish-$rid/appsettings.json"
            $settings = Get-Content -Path $settingsPath -Raw
            $settings = $settings -replace '"CurrentVersion"\s*:\s*"[^"]*"', "`"CurrentVersion`": `"$version`""
            Set-Content -Path $settingsPath -Value $settings -NoNewline -Encoding UTF8

            $zip = "myapp-$version-$rid.zip"
            Compress-Archive -Path "publish-$rid/*" -DestinationPath $zip -Force
            Copy-Item $zip -Destination site

            $assets += [ordered]@{
              name = $zip
              url = "$siteUrl/$zip"
              sha256 = (Get-FileHash -Path $zip -Algorithm SHA256).Hash.ToLowerInvariant()
              contentType = 'application/zip'
              size = (Get-Item $zip).Length
            }
          }

          $manifest = [ordered]@{
            version = $version
            name = "MyApp $version"
            notes = "Release $version."
            prerelease = $false
            publishedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
            assets = $assets
          }
          $manifest | ConvertTo-Json -Depth 5 | Set-Content -Path site/latest.json -Encoding UTF8

      - uses: actions/configure-pages@v5

      - uses: actions/upload-pages-artifact@v3
        with:
          path: site

  deploy:
    needs: build
    runs-on: ubuntu-latest
    environment:
      name: github-pages
      url: ${{ steps.deployment.outputs.page_url }}
    steps:
      - id: deployment
        uses: actions/deploy-pages@v4
```

The workflow triggers on tags like `v1.2.0` or manually via Actions. Static hosting on your own
server or CDN works the same way: generate `latest.json` and publish the folder/archives wherever
your host expects them.

## Step 5 — Publish and verify

```
git tag v1.2.0
git push origin v1.2.0
```

Verify the manifest is reachable and valid:

```
curl https://myorg.github.io/myapp-releases/latest.json
```

Then run the application built from an older version. It should report the new version, download
the archive matching its RID, verify the SHA-256 hash and install it.

## Moving from GitHub Releases to a manifest

- Point `Source:Kind` to `Manifest` and set `Source:ManifestUrl`; remove the GitHub-only keys
  (and the `AppUp.GitHub` package if you no longer use it).
- Clear `TagPrefix` (not used).
- Keep `AssetPrefix`, `Rid`/auto-detection and `CurrentVersion` as they are.
- Include `sha256` in the manifest if you want download integrity verification; this is the main
  advantage over the GitHub source, which does not expose asset hashes to AppUp.
