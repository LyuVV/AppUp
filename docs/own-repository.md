# Releases in the application repository

**Scenario:** the application's source code and its GitHub Releases live in the same repository.
This is the simplest setup; use it when one repository holds one application.

If the source repository must stay private while releases are public, or several applications
share one release feed, use [the shared release repository scenario](shared-release-repository.md)
instead.

## How it fits together

```
myorg/MyApp (GitHub repository)
├── source code + .github/workflows/publish-release.yml
└── Releases
    ├── tag myapp-1.2.0  →  myapp-1.2.0-win-x64.zip
    │                    →  myapp-1.2.0-win-x86.zip
    └── tag myapp-1.1.0  →  myapp-1.1.0-win-x64.zip
                           myapp-1.1.0-win-x86.zip
```

The application at runtime reads its own repository releases (`Owner: "myorg"`, `Repository: "MyApp"`).

## Step 1 — Prepare the application repository

1. Create (or use an existing) GitHub repository, e.g. `myorg/MyApp`.
2. Make sure Actions can create releases:
   - open **Settings → Actions → General → Workflow permissions**;
   - select **Read and write permissions** (or rely on the workflow-level
     `permissions: contents: write`, as long as organization policy allows it).
3. Public repository: no runtime token is needed. Private repository: see
   [Step 6](#step-6--private-repository-runtime-token).

## Step 2 — Register AppUp and configure `appsettings.json`

Install the core package and the GitHub provider package:

```
dotnet add package AppUp
dotnet add package AppUp.GitHub
```

Register both in the service collection (`services.AddAppUp(configuration);` and
`services.AddAppUpGitHub(configuration);`), then add the configuration:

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
      "Repository": "MyApp",
      "TokenEnvironmentVariable": "APPUP_GITHUB_TOKEN",
      "TimeoutSeconds": 30
    }
  }
}
```

`Rid` is intentionally omitted: it is detected automatically from the process architecture on
Windows (`win-x64`, `win-x86`, `win-arm64`, `win-arm`). See
[configuration.md](configuration.md#platform-rid-detection) for details.

## Step 3 — Choose tag and asset names

Use the same conventions as the workflow below:

- Release tag: `myapp-<version>`, e.g. `myapp-1.2.0`.
  The workflow triggers on tags matching `myapp-*` and strips the prefix before publishing.
- Asset names must start with `AssetPrefix` (`myapp`) and contain the RID:
  `myapp-<version>-win-x64.zip`, `myapp-<version>-win-x86.zip`.
- `CurrentVersion` in the published `appsettings.json` is rewritten by CI to the release version,
  so the installed copy reports the correct version. The copy committed to the repository can keep
  any baseline version (for example `1.0.0`).

## Step 4 — Add the publish workflow

Create `.github/workflows/publish-release.yml` (replace `MyApp.csproj`, `myapp`, `myorg/MyApp`,
titles and the RID list with your values):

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

      - name: Create or update GitHub release
        shell: pwsh
        env:
          GH_TOKEN: ${{ github.token }}
        run: |
          $version = '${{ steps.version.outputs.version }}'
          $tag = "myapp-$version"
          $artifacts = @('${{ steps.package.outputs.archives }}'.Split(' '))
          $ErrorActionPreference = 'Stop'

          gh release create $tag @artifacts `
            --repo ${{ github.repository }} `
            --title "MyApp $version" `
            --notes "Release $version."
          if ($LASTEXITCODE -ne 0) {
            gh release upload $tag @artifacts --repo ${{ github.repository }} --clobber
            if ($LASTEXITCODE -ne 0) {
              throw "Failed to publish release $tag to ${{ github.repository }}."
            }
          }
```

Notes:

- `appsettings.json` must be copied to the publish output. In the project file:

  ```xml
  <ItemGroup>
    <None Update="appsettings.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </None>
  </ItemGroup>
  ```

  If its content changes at publish time (like above), make sure the copy happens as part of
  publish (as shown in the sample project).
- The workflow publishes framework-dependent builds. Target machines need the matching .NET
  runtime installed. Add `--self-contained true` to `dotnet publish` if the application must run
  without a pre-installed runtime.
- The RID list controls which architectures are published. Add `win-arm64`/`win-arm` if needed; an
  architecture without a matching asset will not report an update (by design).
- The workflow is idempotent per tag: if the release already exists, the archives are re-uploaded
  with `--clobber`.

## Step 5 — Publish a release

Commit and push the workflow, then create and push a tag:

```
git add .github/workflows/publish-release.yml
git commit -m "Add release workflow"
git push origin main

git tag myapp-1.0.0
git push origin myapp-1.0.0
```

Alternatively, run **Actions → Publish app release → Run workflow** and enter the version.

To re-run an existing version, either trigger the workflow manually (the upload step overwrites
assets) or move the tag:

```
git push origin :refs/tags/myapp-1.0.0
git tag -f myapp-1.0.0
git push origin myapp-1.0.0
```

## Step 6 — Private repository runtime token

If the application repository (and thus its Releases) is **private**, the running application needs
a token to read releases and download assets:

1. On GitHub open **Settings → Developer settings → Personal access tokens → Fine-grained
   tokens → Generate new token**.
2. Repository access: **Only select repositories** → `MyApp`.
3. Repository permissions: **Contents: Read-only** (Metadata is added automatically).
4. Set an expiration date and plan to rotate the token.
5. Set it on user machines as an environment variable named `APPUP_GITHUB_TOKEN` (matching
   `GitHubUpdateOptions.TokenEnvironmentVariable` / `Updater:Source:TokenEnvironmentVariable`).
   For example in PowerShell:

   ```powershell
   $env:APPUP_GITHUB_TOKEN = "github_pat_..."
   ```

   The library reads the environment variable on each request; do not put the token in
   `appsettings.json` or commit it.

If the repository is public, nothing needs to be set: the library sends no Authorization header
when the environment variable is missing.

## Step 7 — Verify

```
gh release list --repo myorg/MyApp
gh release view myapp-1.0.0 --repo myorg/MyApp
```

Run the application built from an older version. It should print that an update is available for
`myapp-1.0.0`; accept the update to download, install and restart into the new version.
