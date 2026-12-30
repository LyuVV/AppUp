using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AppUp.OwnHubMiddleware;

/// <summary>Dependency injection registrations for the OwnHub release middleware.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the OwnHub release middleware and binds <see cref="OwnHubMiddlewareOptions"/>
    /// from the <see cref="OwnHubMiddlewareOptions.SectionName"/> section of <paramref name="configuration"/>.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configuration">The configuration containing the "OwnHubMiddleware" section.</param>
    public static IServiceCollection AddAppUpOwnHubMiddleware(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<OwnHubMiddlewareOptions>(configuration.GetSection(OwnHubMiddlewareOptions.SectionName));
        return services;
    }

    /// <summary>Registers the OwnHub release middleware and configures <see cref="OwnHubMiddlewareOptions"/> in code.</summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configure">Configuration callback for <see cref="OwnHubMiddlewareOptions"/>.</param>
    public static IServiceCollection AddAppUpOwnHubMiddleware(
        this IServiceCollection services,
        Action<OwnHubMiddlewareOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.Configure(configure);
        return services;
    }
}
