using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AppUp.GitHub;

/// <summary>Dependency injection registrations for the GitHub update source.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the GitHub update source provider and binds <see cref="GitHubUpdateOptions"/>
    /// from the "Updater:Source" section of <paramref name="configuration"/>.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configuration">The root configuration containing the "Updater" section.</param>
    public static IServiceCollection AddAppUpGitHub(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<GitHubUpdateOptions>(
            configuration.GetSection($"{UpdaterOptions.SectionName}:Source"));
        return AddGitHub(services);
    }

    /// <summary>
    /// Registers the GitHub update source provider and configures <see cref="GitHubUpdateOptions"/> in code.
    /// Set <c>UpdaterOptions.Source.Kind = "GitHub"</c> when registering AppUp.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configure">Configuration callback for <see cref="GitHubUpdateOptions"/>.</param>
    public static IServiceCollection AddAppUpGitHub(
        this IServiceCollection services,
        Action<GitHubUpdateOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.Configure(configure);
        return AddGitHub(services);
    }

    private static IServiceCollection AddGitHub(IServiceCollection services)
    {
        services.AddHttpClient(GitHubUpdateSource.HttpClientName, (serviceProvider, client) =>
        {
            GitHubUpdateOptions options = serviceProvider.GetRequiredService<IOptions<GitHubUpdateOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IUpdateSourceProvider, GitHubUpdateSourceProvider>());
        return services;
    }
}
