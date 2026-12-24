using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AppUp.Gitee;

/// <summary>Dependency injection registrations for the Gitee update source.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Gitee update source provider and binds <see cref="GiteeUpdateOptions"/>
    /// from the "Updater:Source" section of <paramref name="configuration"/>.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configuration">The root configuration containing the "Updater" section.</param>
    public static IServiceCollection AddAppUpGitee(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<GiteeUpdateOptions>(
            configuration.GetSection($"{UpdaterOptions.SectionName}:Source"));
        return AddGitee(services);
    }

    /// <summary>
    /// Registers the Gitee update source provider and configures <see cref="GiteeUpdateOptions"/> in code.
    /// Set <c>UpdaterOptions.Source.Kind = "Gitee"</c> when registering AppUp.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configure">Configuration callback for <see cref="GiteeUpdateOptions"/>.</param>
    public static IServiceCollection AddAppUpGitee(
        this IServiceCollection services,
        Action<GiteeUpdateOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.Configure(configure);
        return AddGitee(services);
    }

    private static IServiceCollection AddGitee(IServiceCollection services)
    {
        services.AddHttpClient(GiteeUpdateSource.HttpClientName, (serviceProvider, client) =>
        {
            GiteeUpdateOptions options = serviceProvider.GetRequiredService<IOptions<GiteeUpdateOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IUpdateSourceProvider, GiteeUpdateSourceProvider>());
        return services;
    }
}
