# Update providers

AppUp core contains the updater pipeline, the built-in HTTP manifest source and the
`IUpdateSourceProvider` extension point. Each hosting service is shipped as a separate package:

| Package | `Source:Kind` | Release source |
|---|---|---|
| `AppUp` | `Manifest` | JSON manifest over HTTP(S) |
| `AppUp.GitHub` | `GitHub` | GitHub Releases |
| `AppUp.GitLab` | `GitLab` | GitLab Releases |
| `AppUp.Bitbucket` | `Bitbucket` | Bitbucket Cloud tags and downloads |
| `AppUp.GitVerse` | `GitVerse` | GitVerse Releases |
| `AppUp.Gitee` | `Gitee` | Gitee Releases |
| `AppUp.OwnHub` | `OwnHub` | OwnHub middleware REST API |

Install the core package and only the provider packages your application needs:

```
dotnet add package AppUp
dotnet add package AppUp.GitHub
```

Register the updater and one or more providers. Provider options are bound from the same
`Updater:Source` section as the core options:

```csharp
using AppUp;
using AppUp.GitHub;

services.AddAppUp(configuration);
services.AddAppUpGitHub(configuration);
```

All providers are selected by `Updater:Source:Kind`, compared case-insensitively. Only a provider
whose package is registered can be selected; resolving `IUpdateSource` for an unknown or
unregistered kind throws an `InvalidOperationException` listing the registered kinds.

Common source keys:

| Key | Default | Description |
|---|---|---|
| `Kind` | `Manifest` | Provider kind, e.g. `GitHub`, `GitLab`, `Bitbucket`, `GitVerse`, `Gitee`, `OwnHub` or `Manifest`. |
| `TimeoutSeconds` | `30` | HTTP timeout in seconds for source requests and asset downloads. |
| `ManifestUrl` | `null` | Absolute manifest URL. Required when `Kind` is `Manifest`. |

Provider packages bind their own option class from `Updater:Source` (for example
`GitHubUpdateOptions`). The same keys can be configured in code with
`services.AddAppUpGitHub(o => { ... })`. Release-feed providers (`GitHub`, `GitLab`, `Bitbucket`,
`GitVerse`, `Gitee`) also expose `MaxPages` (default `10`) to bound how many feed pages are fetched
per call. Next-page links are followed only when they stay on the same HTTP(S) origin as the
current request, so API tokens are never forwarded to a different host advertised in a pagination
header or response body.

## GitHub Releases (`AppUp.GitHub`)

```json
{
  "Source": {
    "Kind": "GitHub",
    "Owner": "octocat",
    "Repository": "MyApp",
    "TokenEnvironmentVariable": "APPUP_GITHUB_TOKEN",
    "TimeoutSeconds": 30,
    "MaxPages": 10
  }
}
```

| Option | Default | Description |
|---|---|---|
| `Owner` | — | Repository owner (user or organization). Required. |
| `Repository` | — | Repository name. Required. |
| `Token` | `null` | GitHub token. Prefer `TokenEnvironmentVariable`. |
| `TokenEnvironmentVariable` | `GITHUB_TOKEN` | Environment variable read when `Token` is empty. Use an application-specific variable such as `APPUP_GITHUB_TOKEN` to avoid unrelated shell tokens. |
| `TimeoutSeconds` | `30` | HTTP timeout in seconds. |
| `ApiBaseAddress` | `https://api.github.com` | Alternative API base address (GitHub Enterprise or tests). |
| `MaxPages` | `10` | Maximum number of release pages fetched per call. Values below 1 are treated as 1. |

Behavior:

- Requests `GET {ApiBaseAddress}/repos/{Owner}/{Repository}/releases?per_page=20` and follows the
  `Link` header (`rel="next"`) until the last page or `MaxPages` pages are fetched. If `Link` has
  no next entry, a non-empty `X-Next-Page` header is used as a fallback. Results from all pages
  are merged and sorted together.
- Draft releases are skipped; pre-release releases are skipped when `IncludePrereleases` is
  `false`.
- Requests use `Authorization: Bearer <token>` when a token is available, including private
  repository asset downloads.

## GitLab Releases (`AppUp.GitLab`)

```json
{
  "Source": {
    "Kind": "GitLab",
    "Project": "group/project",
    "TokenEnvironmentVariable": "APPUP_GITLAB_TOKEN",
    "TimeoutSeconds": 30,
    "MaxPages": 10
  }
}
```

| Option | Default | Description |
|---|---|---|
| `Project` | — | Project path with namespace (`group/project`) or numeric project ID. Required. |
| `Token` | `null` | GitLab access token. Prefer `TokenEnvironmentVariable`. |
| `TokenEnvironmentVariable` | `GITLAB_TOKEN` | Environment variable read when `Token` is empty. |
| `TimeoutSeconds` | `30` | HTTP timeout in seconds. |
| `ApiBaseAddress` | `https://gitlab.com/api/v4` | GitLab API base address (self-managed GitLab or tests). |
| `MaxPages` | `10` | Maximum number of release pages fetched per call. Values below 1 are treated as 1. |

Behavior:

- Requests `GET {ApiBaseAddress}/projects/{url-encoded Project}/releases?per_page=20` and
  paginates using the `Link` header (`rel="next"`) or, when no next link is present, the
  `X-Next-Page` header (adding or replacing the `page` query parameter). Stops at the last page or
  after `MaxPages` pages.
- Sends the token as the `PRIVATE-TOKEN` header when available.
- Upcoming releases are skipped. Pre-release status is inferred from the SemVer tag (`HasPreRelease`).
- Release assets come from `assets.links[]`; `direct_asset_url` is preferred over `url` when
  present. Automatic source archives in `assets.sources[]` are not exposed as assets.
- The token is sent with asset downloads only when the asset URL host matches the configured API
  host; external CDN links receive no token.

## Bitbucket Cloud (`AppUp.Bitbucket`)

```json
{
  "Source": {
    "Kind": "Bitbucket",
    "Workspace": "my-workspace",
    "Repository": "my-repo",
    "TokenEnvironmentVariable": "APPUP_BITBUCKET_TOKEN",
    "TimeoutSeconds": 30,
    "MaxPages": 10
  }
}
```

| Option | Default | Description |
|---|---|---|
| `Workspace` | — | Bitbucket Cloud workspace ID or slug. Required. |
| `Repository` | — | Repository slug. Required. |
| `Token` | `null` | Access token or app password. Prefer `TokenEnvironmentVariable`. |
| `Username` | `null` | Optional username/Atlassian account email. When set, authentication uses `Basic` (`Username:Token`); otherwise `Bearer`. |
| `TokenEnvironmentVariable` | `BITBUCKET_TOKEN` | Environment variable read when `Token` is empty. |
| `TimeoutSeconds` | `30` | HTTP timeout in seconds. |
| `ApiBaseAddress` | `https://api.bitbucket.org/2.0` | Bitbucket API base address (tests). |
| `MaxPages` | `10` | Maximum number of pages fetched for each feed (tags and downloads). Values below 1 are treated as 1. |

Behavior and limitations:

- **Bitbucket Cloud only.** Bitbucket Server/Data Center is not supported.
- Bitbucket Cloud has no Releases API. Repository **tags** are exposed as AppUp releases
  (`GET .../refs/tags?pagelen=20`) and repository **Downloads** are exposed as assets
  (`GET .../downloads?pagelen=100`). Both feeds follow the `next` URL returned in each response
  body until there is no next page or `MaxPages` pages are fetched.
- Downloads do not carry version metadata, so every tag receives the same current download list.
  Prefer using a separate repository or stable filenames when using `DownloadAsync(version)` with an
  older tag; update checks always target the latest tag.
- Pre-release status is inferred from the SemVer tag.
- The token is sent with asset downloads only when the asset URL host matches the configured API
  host.

## GitVerse Releases (`AppUp.GitVerse`)

```json
{
  "Source": {
    "Kind": "GitVerse",
    "Owner": "my-org",
    "Repository": "MyApp",
    "TokenEnvironmentVariable": "APPUP_GITVERSE_TOKEN",
    "TimeoutSeconds": 30,
    "MaxPages": 10
  }
}
```

| Option | Default | Description |
|---|---|---|
| `Owner` | — | GitVerse user or organization. Required. |
| `Repository` | — | Repository name. Required. |
| `Token` | `null` | GitVerse token. Prefer `TokenEnvironmentVariable`. |
| `TokenEnvironmentVariable` | `GITVERSE_TOKEN` | Environment variable read when `Token` is empty. |
| `TimeoutSeconds` | `30` | HTTP timeout in seconds. |
| `ApiBaseAddress` | `https://api.gitverse.ru` | GitVerse API base address (tests). |
| `MaxPages` | `10` | Maximum number of release pages fetched per call. Values below 1 are treated as 1. |

Behavior:

- Requests `GET {ApiBaseAddress}/repos/{Owner}/{Repository}/releases?per_page=20` and follows the
  `Link` header (`rel="next"`), falling back to `X-Next-Page`, until the last page or `MaxPages`
  pages are fetched.
- Sends `Authorization: Bearer <token>` and
  `Accept: application/vnd.gitverse.object+json;version=1`. The GitVerse API requires a token
  even to read public data.
- Draft releases are skipped; pre-release releases are skipped when `IncludePrereleases` is `false`.
- Assets prefer `browser_download_url` and fall back to `url`; asset downloads carry the bearer
  token.

## Gitee Releases (`AppUp.Gitee`)

```json
{
  "Source": {
    "Kind": "Gitee",
    "Owner": "my-org",
    "Repository": "MyApp",
    "TokenEnvironmentVariable": "APPUP_GITEE_TOKEN",
    "TimeoutSeconds": 30,
    "MaxPages": 10
  }
}
```

| Option | Default | Description |
|---|---|---|
| `Owner` | — | Gitee user or organization. Required. |
| `Repository` | — | Repository name. Required. |
| `Token` | `null` | Gitee access token. Prefer `TokenEnvironmentVariable`. |
| `TokenEnvironmentVariable` | `GITEE_TOKEN` | Environment variable read when `Token` is empty. |
| `TimeoutSeconds` | `30` | HTTP timeout in seconds. |
| `ApiBaseAddress` | `https://gitee.com/api/v5` | Gitee API base address (tests). |
| `MaxPages` | `10` | Maximum number of release pages fetched per call. Values below 1 are treated as 1. |

Behavior:

- Requests `GET {ApiBaseAddress}/repos/{Owner}/{Repository}/releases?per_page=20&direction=desc`
  and follows the `Link` header (`rel="next"`), falling back to `X-Next-Page` (adding or replacing
  the `page` query parameter while keeping `per_page` and `direction`), until the last page or
  `MaxPages` pages are fetched.
- Sends the token as `Authorization: token <token>` when available.
- Draft releases are skipped; pre-release releases are skipped when `IncludePrereleases` is `false`.
- Assets come from `assets[]` and download from `browser_download_url`. The token is sent to
  downloads only when the asset URL host matches the configured API host.

## OwnHub middleware (`AppUp.OwnHub`)

```json
{
  "Source": {
    "Kind": "OwnHub",
    "BaseUrl": "https://updates.example.com/appup/api",
    "TimeoutSeconds": 30
  }
}
```

| Option | Default | Description |
|---|---|---|
| `BaseUrl` | — | Absolute HTTP(S) URL of the OwnHub middleware API, including the route prefix. Required. |
| `TimeoutSeconds` | `30` | HTTP timeout in seconds. |

Behavior:

- `GetReleasesAsync` requests `GET {BaseUrl}/versions`; `GetLatestReleaseAsync` requests
  `GET {BaseUrl}/latest` and `GetVersionChangelogAsync` requests
  `GET {BaseUrl}/versions/{version}/changelog`.
- The middleware returns a single JSON list (no pagination) sorted newest Semantic Version first.
- Asset URLs returned by `/versions` are relative and are resolved against `BaseUrl`; missing or
  non-HTTP(S) asset URLs are skipped.
- Downloads use the shared `HttpDownloader` pipeline with progress reporting and SHA-256
  verification against the hash stored by the middleware.
- The provider stores no credentials and implements no authentication scheme. Configure the named
  HTTP client `AppUp.OwnHub` (or pass `configureClient` to `AddAppUpOwnHub`) to add an
  `Authorization` header or other default headers; they are sent with metadata requests and asset
  downloads. See [ownhub-client.md](ownhub-client.md) for details and
  [ownhub-middleware.md](ownhub-middleware.md) for the server API.

## HTTP manifest (`AppUp`, built in)

`Manifest` is registered by `AddAppUp` and requires no extra package. Set `Source:Kind` to
`Manifest` and provide `Source:ManifestUrl`. See [manifest-source.md](manifest-source.md) for the
manifest format and hosting examples.

The manifest source performs plain unauthenticated GET requests; only use it for publicly reachable
URLs.

## Custom providers

Implement `IUpdateSourceProvider` and register it in the service collection:

```csharp
public sealed class MySourceProvider : IUpdateSourceProvider
{
    public string Kind => "MySource";

    public IUpdateSource Create(IServiceProvider services)
    {
        MySourceOptions options = services.GetRequiredService<IOptions<MySourceOptions>>().Value;
        return new MyUpdateSource(options);
    }
}

services.Configure<MySourceOptions>(configuration.GetSection("Updater:Source"));
services.AddSingleton<IUpdateSourceProvider, MySourceProvider>();
```

The provider receives the service provider when `IUpdateSource` is resolved, so it can use
`IHttpClientFactory` and logging from DI. Use `HttpDownloader` for shared HTTP download, progress
and SHA-256 handling.

## Migrating from AppUp 2.x

`AppUp` 3.0.0 removes the built-in GitHub source from the core package and removes the
`UpdateSourceKind` enum:

1. Add the provider package: `dotnet add package AppUp.GitHub`.
2. Register it after `AddAppUp`: `services.AddAppUpGitHub(configuration)`.
3. Set `Updater:Source:Kind` to `"GitHub"` (or another provider kind) in configuration.
4. Move GitHub-specific settings into `GitHubUpdateOptions` or keep them under `Updater:Source`
   for configuration binding.
5. Replace `UpdateSourceKind.GitHub` with `"GitHub"` and construct providers with their own option
   type, for example `new GitHubUpdateSource(new GitHubUpdateOptions { ... })`.
