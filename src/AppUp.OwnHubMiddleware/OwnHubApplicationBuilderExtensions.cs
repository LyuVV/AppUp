using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AppUp.OwnHubMiddleware;

/// <summary>Application pipeline registrations for the OwnHub release middleware.</summary>
public static class OwnHubApplicationBuilderExtensions
{
    /// <summary>
    /// Adds the OwnHub release API middleware to the request pipeline. Register options first with
    /// <c>AddAppUpOwnHubMiddleware</c>. Paths outside the configured route prefix are passed to the next middleware.
    /// </summary>
    /// <param name="app">The application builder to add the middleware to.</param>
    public static IApplicationBuilder UseAppUpOwnHubMiddleware(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        OwnHubMiddlewareOptions options = app.ApplicationServices
            .GetRequiredService<IOptions<OwnHubMiddlewareOptions>>()
            .Value;
        string routePrefix = OwnHubApiMiddleware.NormalizeRoutePrefix(options.RoutePrefix);
        string storagePath = ResolveStoragePath(options.StoragePath, app.ApplicationServices);
        var store = new FileSystemReleaseStore(storagePath);
        ILogger<OwnHubApiMiddleware> logger = app.ApplicationServices
            .GetService<ILogger<OwnHubApiMiddleware>>() ?? NullLogger<OwnHubApiMiddleware>.Instance;
        var middleware = new OwnHubApiMiddleware(routePrefix, store, logger);

        return app.Use(next => context => middleware.InvokeAsync(context, next));
    }

    internal static string ResolveStoragePath(string? configured, IServiceProvider services)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException("OwnHubMiddlewareOptions.StoragePath must be configured.");
        }

        string path = configured.Trim();
        if (Path.IsPathRooted(path))
        {
            return Path.GetFullPath(path);
        }

        IWebHostEnvironment? environment = services.GetService<IWebHostEnvironment>();
        string basePath = environment?.ContentRootPath ?? AppContext.BaseDirectory;
        return Path.GetFullPath(Path.Combine(basePath, path));
    }
}
