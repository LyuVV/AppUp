# OwnHub middleware

**Scenario:** the application's updates are served from an ASP.NET Core host you control.
`AppUp.OwnHubMiddleware` embeds a release API into that host: it stores releases on the local file
system, exposes JSON endpoints for version lists, changelogs and uploads, serves asset downloads
and publishes a manifest compatible with the built-in `Manifest` source.

The middleware is not a standalone server. It has no HTML page, no built-in authentication and no
application-level upload limits; those concerns belong to the host application.

## Setup

Add the package to the ASP.NET Core project:

```
dotnet add package AppUp.OwnHubMiddleware
```

Register options and add the middleware to the pipeline:

```csharp
using AppUp.OwnHubMiddleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAppUpOwnHubMiddleware(builder.Configuration);

var app = builder.Build();

// Protect write/delete routes (and downloads if needed) with your own middleware here.
app.UseAppUpOwnHubMiddleware();

app.Run();
```

Code-first configuration works the same way:

```csharp
builder.Services.AddAppUpOwnHubMiddleware(options =>
{
    options.RoutePrefix = "/appup/api";
    options.StoragePath = "appup-releases";
});
```

`appsettings.json`:

```json
{
  "OwnHubMiddleware": {
    "RoutePrefix": "/appup/api",
    "StoragePath": "appup-releases"
  }
}
```

| Option | Default | Description |
|---|---|---|
| `RoutePrefix` | `/appup/api` | Base path of the REST API. Must contain at least one path segment; leading/trailing slashes are normalized. |
| `StoragePath` | `appup-releases` | Folder that contains one subfolder per version. Relative paths resolve against the host content root (or the application base directory when no web host is available). |

Requests outside `RoutePrefix` are passed to the next middleware unchanged.

## Storage layout

```
appup-releases/
  1.2.0/
    release.json
    myapp-1.2.0-win-x64.zip
  1.3.0/
    release.json
    myapp-1.3.0-win-x64.zip
```

- Folder names are canonical Semantic Version 2.0.0 strings; input such as `v1.2.0` is normalized
  to `1.2.0`.
- Each version folder contains `release.json` with the version metadata and the asset list. The
  server computes each asset's SHA-256 hash and size while streaming the upload; the upload's
  `Content-Type` header is stored as `contentType` when present.
- Asset names must be plain file names: directory separators, `..`, control characters, invalid
  file-name characters, trailing dots, Windows reserved device names (`CON`, `NUL`, `COM1`, ...) and
  the reserved `release.json` name are rejected. Version and asset paths are additionally checked
  after normalization to stay inside the storage folder.
- The middleware does not impose upload size or asset count limits. Configure Kestrel, ASP.NET
  Core request limits or a reverse proxy in the host if you need quotas.

Version metadata in `release.json` (also returned by the API):

```json
{
  "version": "1.2.0",
  "name": "MyApp 1.2.0",
  "changelog": "Release notes for this version.",
  "publishedAt": "2026-12-01T10:00:00+00:00",
  "prerelease": false,
  "assets": [
    {
      "name": "myapp-1.2.0-win-x64.zip",
      "size": 123456,
      "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
      "contentType": "application/zip"
    }
  ]
}
```

`name`, `changelog` and `publishedAt` are optional. When `publishedAt` is omitted on creation the
server records the current UTC time; on update, omitted `name`, `changelog`, `publishedAt` and
`prerelease` fields keep their previous values. Sending `null` for `name` or `changelog` clears the
stored value. Uploading an asset with an existing name replaces the file and its metadata, rolling
back the file replacement if the metadata cannot be written. Changelog absence is not an error.

## REST API

All paths below are relative to `RoutePrefix` (default `/appup/api`). Errors are returned as JSON
with an `error` message; invalid versions, asset names or JSON return `400`, missing resources
return `404`, and unsupported methods return `405` with an `Allow` header.

| Method | Path | Description |
|---|---|---|
| `GET` | `/versions` | List all versions, newest Semantic Version first. Each item includes metadata and its `assets` with `sha256`, `size` and `contentType`. |
| `POST` | `/versions` | Create or update a version. Body: `version` (required), `name`, `changelog`, `publishedAt`, `prerelease`; omitted fields keep existing values on update. Returns `201` when created or `200` when updated. |
| `GET` | `/versions/{version}` | Get one version and its assets, or `404`. |
| `DELETE` | `/versions/{version}` | Remove the version folder (metadata and assets). Returns `204`, or `404` when absent. |
| `GET` | `/versions/{version}/changelog` | Returns `{ "version": "...", "changelog": "..." }`. Returns `changelog: null` with `200` when the version exists without a changelog. |
| `POST` | `/versions/{version}/assets/{name}` | Upload an asset as the raw request body. Returns `201` when created or `200` when replaced, with the asset metadata JSON and `Location`. |
| `GET` | `/downloads/{version}/{asset}` | Download the asset bytes with the stored `contentType` (or `application/octet-stream` when none was stored). |
| `GET` | `/latest` | Return a `ReleaseManifest` compatible with `ManifestUpdateSource`; `404` when no versions exist. |

Asset entries in version responses include a relative `url` such as
`/appup/api/downloads/1.2.0/myapp-1.2.0-win-x64.zip` (prefixed with the request `PathBase` when
the host sets one). `Location` headers use the same path. In `/latest`, asset URLs are absolute for
the current request (`scheme://host` plus `PathBase` and `RoutePrefix`), because
`ManifestUpdateSource` requires absolute URLs.

`GET /latest` returns the newest version in the top-level manifest fields and also includes a
`releases` array with every version, newest first. That allows `ManifestUpdateSource` and
`IUpdater.GetChangelogAsync()` to use the endpoint directly:

```json
{
  "Updater": {
    "CurrentVersion": "1.0.0",
    "AssetPrefix": "myapp",
    "Source": {
      "Kind": "Manifest",
      "ManifestUrl": "https://updates.example.com/appup/api/latest"
    }
  }
}
```

The manifest response is generated from the incoming request's scheme and host. When the host runs
behind a reverse proxy, configure ASP.NET Core forwarded headers so those values match the public
URL.

## Client library

Use the separate `AppUp.OwnHub` package to consume this API with the typed provider instead of the
`Manifest` source. It maps `/versions`, `/latest` and `/versions/{version}/changelog` to AppUp
releases and verifies downloaded assets with the stored SHA-256 hash:

```csharp
using AppUp;
using AppUp.OwnHub;

services.AddAppUp(configuration);
services.AddAppUpOwnHub(configuration);
```

Set `Updater:Source:Kind` to `OwnHub` and `Updater:Source:BaseUrl` to the middleware base URL, for
example `https://updates.example.com/appup/api`. Authentication is configured on the underlying
`HttpClient` by the caller. See [ownhub-client.md](ownhub-client.md) for options, client
configuration and authentication examples.

## Publishing releases

Upload metadata first and then each asset:

```
curl -X POST https://example.com/appup/api/versions \
  -H "Content-Type: application/json" \
  -d '{"version":"1.2.0","name":"MyApp 1.2.0","changelog":"Added the update dialog."}'

curl -X POST https://example.com/appup/api/versions/1.2.0/assets/myapp-1.2.0-win-x64.zip \
  -H "Content-Type: application/zip" \
  --data-binary @myapp-1.2.0-win-x64.zip
```

`publishedAt` is optional; use ISO 8601 when you need a specific timestamp. Mark pre-releases with
`"prerelease": true`; clients skip them unless `IncludePrereleases` is enabled.

## Authentication and authorization

The middleware has no built-in authentication or API key handling. Protect write and delete routes
(and downloads when updates are private) with the host application's authentication middleware
placed before `UseAppUpOwnHubMiddleware()`. For example, a simple API key check for non-GET
requests:

```csharp
string routePrefix = (app.Configuration["OwnHubMiddleware:RoutePrefix"] ?? "/appup/api").Trim().Trim('/');
routePrefix = "/" + routePrefix;

app.UseWhen(
    context => context.Request.Path.StartsWithSegments(routePrefix)
        && !HttpMethods.IsGet(context.Request.Method),
    branch => branch.Use(async (context, next) =>
    {
        string? expected = Environment.GetEnvironmentVariable("OWNHUB_API_KEY");
        string? provided = context.Request.Headers["X-Api-Key"];
        if (string.IsNullOrEmpty(expected) || !string.Equals(provided, expected, StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await next();
    }));

app.UseAppUpOwnHubMiddleware();
```

`routePrefix` follows the same configuration value as `OwnHubMiddlewareOptions.RoutePrefix`, so
the protection also applies when you change the route prefix.

Read the key from configuration or an environment variable; never commit it to the repository. If
downloads must also be protected, include `downloads` requests in the check and configure the
client's HTTP access accordingly. Because the middleware handles paths directly rather than through
endpoint routing, path-based middleware or `UseWhen` is the simplest way to apply policies.
