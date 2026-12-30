# OwnHub client

**Scenario:** updates are published through the [OwnHub middleware](ownhub-middleware.md) and the
application checks for updates with its REST API. `AppUp.OwnHub` is the matching provider package:
it lists versions, resolves the latest release, reads optional changelogs and downloads assets
through the shared AppUp pipeline.

## Setup

Add the client package to the application project:

```
dotnet add package AppUp.OwnHub
```

Add the package to the project that checks for updates, not to the host running the middleware. The
host uses `AppUp.OwnHubMiddleware` (see [ownhub-middleware.md](ownhub-middleware.md) for its setup
and REST API).

Configure the source in `appsettings.json`:

```json
{
  "Updater": {
    "CurrentVersion": "1.0.0",
    "AssetPrefix": "myapp",
    "Rid": "win-x64",
    "Source": {
      "Kind": "OwnHub",
      "BaseUrl": "https://updates.example.com/appup/api",
      "TimeoutSeconds": 30
    }
  }
}
```

`BaseUrl` is the absolute URL of the middleware route prefix (the default
`OwnHubMiddlewareOptions.RoutePrefix` is `/appup/api`). A reverse proxy path base must be included,
for example `https://example.com/updates/appup/api`. The URL must be HTTP or HTTPS and must not
contain a query string or fragment; a trailing slash is optional.

Register `AppUp` and the OwnHub provider:

```csharp
using AppUp;
using AppUp.OwnHub;

services.AddAppUp(configuration);
services.AddAppUpOwnHub(configuration);
```

Code-first configuration:

```csharp
services.AddAppUp(options =>
{
    options.CurrentVersion = "1.0.0";
    options.AssetPrefix = "myapp";
    options.Source.Kind = "OwnHub";
});
services.AddAppUpOwnHub(options =>
{
    options.BaseUrl = new Uri("https://updates.example.com/appup/api");
    options.TimeoutSeconds = 30;
});
```

The source can also be constructed directly:

```csharp
using var source = new OwnHubUpdateSource(new OwnHubUpdateOptions
{
    BaseUrl = new Uri("https://updates.example.com/appup/api"),
});
```

## Options

`OwnHubUpdateOptions` is bound from `Updater:Source`:

| Option | Default | Description |
|---|---|---|
| `BaseUrl` | — | Absolute HTTP(S) URL of the middleware API (route prefix included). Required. |
| `TimeoutSeconds` | `30` | HTTP timeout in seconds for metadata requests and asset downloads. Values below 1 are treated as 1. |

## Authentication

The client stores no credentials and implements no authentication scheme. Authentication is the
host's responsibility and is passed through the underlying `HttpClient`, whose default request
headers apply to metadata requests and asset downloads. Requests are only sent to the origin of
`BaseUrl`: asset URLs on another origin are skipped during metadata mapping and rejected by
`DownloadAssetAsync`, so caller-configured `Authorization` headers are never forwarded to a
different host.

Use the optional `configureClient` callback of `AddAppUpOwnHub`:

```csharp
services.AddAppUpOwnHub(
    configuration,
    client => client.DefaultRequestHeaders.Authorization =
        new AuthenticationHeaderValue("Bearer", accessToken));
```

Or configure the named HTTP client `AppUp.OwnHub` (`OwnHubUpdateSource.HttpClientName`) directly,
for example with `AddHttpClient`:

```csharp
services.AddHttpClient(OwnHubUpdateSource.HttpClientName, client =>
{
    client.DefaultRequestHeaders.Authorization =
        new AuthenticationHeaderValue("Bearer", accessToken);
});
```

When constructing `OwnHubUpdateSource` manually, pass a pre-configured `HttpClient` as the second
constructor argument. Keep tokens in environment variables or another secret store and never commit
them to the repository.

## Behavior and API mapping

The provider requests the middleware REST API under `BaseUrl`:

- `GetReleasesAsync()` calls `GET /versions` and maps each version to `ReleaseInfo`:
  `version` -> `TagName`, `name` -> `Name`, `changelog` -> `Body` (absent or whitespace becomes
  `null`), `publishedAt` -> `PublishedAt`, `prerelease` -> `IsPrerelease`, and assets to
  `ReleaseAsset` with `name`, `size`, `sha256`, `contentType` and resolved download URL. `HtmlUrl`
  is `null`.
- `GetLatestReleaseAsync()` calls `GET /latest` and returns the newest release. A `404` (no
  versions published) or another non-success status throws `InvalidOperationException`.
- `GetVersionChangelogAsync(version)` calls `GET /versions/{version}/changelog` and returns the
  changelog text, or `null` when the version exists without a changelog.
- Asset `url` values are resolved relative to `BaseUrl`. Root-relative paths such as
  `/updates/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip` resolve against the host root and
  include the request `PathBase` when the host runs the middleware behind a reverse proxy; assets
  with a missing URL, a non-HTTP(S) scheme or a different origin than `BaseUrl` are skipped. When
  an asset has no `name`, the file name is derived from its URL.
- `DownloadAssetAsync` downloads through `HttpDownloader`, supporting progress reporting and
  SHA-256 verification against the `sha256` stored by the middleware. HTTP and I/O failures are
  returned as a failed `DownloadResult`; cancellation is propagated as `OperationCanceledException`.
- Metadata requests throw `InvalidOperationException` with the HTTP status and error body on
  non-success responses; cancellation and timeouts propagate as `OperationCanceledException`. When
  used through `IUpdater`, source failures are reported as `Succeeded == false` results.

`GetReleasesAsync()` and `DownloadAssetAsync()` are part of `IUpdateSource`. The OwnHub-specific
`GetLatestReleaseAsync()` and `GetVersionChangelogAsync()` methods are declared on the concrete
`OwnHubUpdateSource` class: when using DI through `AddAppUpOwnHub`, resolve `IUpdateSource` and cast
it to `OwnHubUpdateSource` to call them (or construct `OwnHubUpdateSource` directly with a
configured `HttpClient`).

The middleware itself has no built-in authentication, so protect private endpoints in the host
application as described in [ownhub-middleware.md](ownhub-middleware.md#authentication-and-authorization).
