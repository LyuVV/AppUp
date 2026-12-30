namespace AppUp.OwnHubMiddleware;

/// <summary>Configuration for the OwnHub release middleware.</summary>
public sealed class OwnHubMiddlewareOptions
{
    /// <summary>The configuration section name used when binding from appsettings.json.</summary>
    public const string SectionName = "OwnHubMiddleware";

    /// <summary>The default route prefix of the OwnHub REST API.</summary>
    public const string DefaultRoutePrefix = "/appup/api";

    /// <summary>The default storage folder, resolved relative to the host content root.</summary>
    public const string DefaultStoragePath = "appup-releases";

    /// <summary>
    /// Base path of the OwnHub REST API, for example <c>/appup/api</c>. Defaults to <see cref="DefaultRoutePrefix"/>.
    /// </summary>
    public string RoutePrefix { get; set; } = DefaultRoutePrefix;

    /// <summary>
    /// Folder where releases are stored, with one subfolder per version. Relative paths are resolved
    /// against the host content root (or the application base directory when no web host is available).
    /// Defaults to <see cref="DefaultStoragePath"/>.
    /// </summary>
    public string StoragePath { get; set; } = DefaultStoragePath;
}
