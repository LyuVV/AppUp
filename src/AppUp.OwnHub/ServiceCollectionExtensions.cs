using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AppUp.OwnHub;

/// <summary>Dependency injection registrations for the OwnHub update source.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the OwnHub update source provider, binds <see cref="OwnHubUpdateOptions"/> from the
    /// "Updater:Source" section of <paramref name="configuration"/> and optionally configures the underlying HTTP client.
    /// Set <c>UpdaterOptions.Source.Kind = "OwnHub"</c> when registering AppUp.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configuration">The root configuration containing the "Updater" section.</param>
    /// <param name="configureClient">
    /// Optional callback that configures the named HTTP client used for metadata and asset requests,
    /// for example to add an <c>Authorization</c> header.
    /// </param>
    public static IServiceCollection AddAppUpOwnHub(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<HttpClient>? configureClient = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<OwnHubUpdateOptions>(
            configuration.GetSection($"{UpdaterOptions.SectionName}:Source"));
        return AddOwnHub(services, configureClient);
    }

    /// <summary>
    /// Registers the OwnHub update source provider, configures <see cref="OwnHubUpdateOptions"/> in code
    /// and optionally configures the underlying HTTP client.
    /// Set <c>UpdaterOptions.Source.Kind = "OwnHub"</c> when registering AppUp.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configure">Configuration callback for <see cref="OwnHubUpdateOptions"/>.</param>
    /// <param name="configureClient">
    /// Optional callback that configures the named HTTP client used for metadata and asset requests,
    /// for example to add an <c>Authorization</c> header.
    /// </param>
    public static IServiceCollection AddAppUpOwnHub(
        this IServiceCollection services,
        Action<OwnHubUpdateOptions> configure,
        Action<HttpClient>? configureClient = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.Configure(configure);
        return AddOwnHub(services, configureClient);
    }

    private static IServiceCollection AddOwnHub(IServiceCollection services, Action<HttpClient>? configureClient)
    {
        services.AddHttpClient(OwnHubUpdateSource.HttpClientName, (serviceProvider, client) =>
        {
            OwnHubUpdateOptions options = serviceProvider.GetRequiredService<IOptions<OwnHubUpdateOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
            configureClient?.Invoke(client);
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IUpdateSourceProvider, OwnHubUpdateSourceProvider>());
        return services;
    }
}
