using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AppUp.Bitbucket;

/// <summary>Dependency injection registrations for the Bitbucket Cloud update source.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Bitbucket update source provider and binds <see cref="BitbucketUpdateOptions"/>
    /// from the "Updater:Source" section of <paramref name="configuration"/>.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configuration">The root configuration containing the "Updater" section.</param>
    public static IServiceCollection AddAppUpBitbucket(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<BitbucketUpdateOptions>(
            configuration.GetSection($"{UpdaterOptions.SectionName}:Source"));
        return AddBitbucket(services);
    }

    /// <summary>
    /// Registers the Bitbucket update source provider and configures <see cref="BitbucketUpdateOptions"/> in code.
    /// Set <c>UpdaterOptions.Source.Kind = "Bitbucket"</c> when registering AppUp.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configure">Configuration callback for <see cref="BitbucketUpdateOptions"/>.</param>
    public static IServiceCollection AddAppUpBitbucket(
        this IServiceCollection services,
        Action<BitbucketUpdateOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.Configure(configure);
        return AddBitbucket(services);
    }

    private static IServiceCollection AddBitbucket(IServiceCollection services)
    {
        services.AddHttpClient(BitbucketUpdateSource.HttpClientName, (serviceProvider, client) =>
        {
            BitbucketUpdateOptions options = serviceProvider.GetRequiredService<IOptions<BitbucketUpdateOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IUpdateSourceProvider, BitbucketUpdateSourceProvider>());
        return services;
    }
}
