using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AppUp.GitLab;

/// <summary>Dependency injection registrations for the GitLab update source.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the GitLab update source provider and binds <see cref="GitLabUpdateOptions"/>
    /// from the "Updater:Source" section of <paramref name="configuration"/>.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configuration">The root configuration containing the "Updater" section.</param>
    public static IServiceCollection AddAppUpGitLab(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<GitLabUpdateOptions>(
            configuration.GetSection($"{UpdaterOptions.SectionName}:Source"));
        return AddGitLab(services);
    }

    /// <summary>
    /// Registers the GitLab update source provider and configures <see cref="GitLabUpdateOptions"/> in code.
    /// Set <c>UpdaterOptions.Source.Kind = "GitLab"</c> when registering AppUp.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configure">Configuration callback for <see cref="GitLabUpdateOptions"/>.</param>
    public static IServiceCollection AddAppUpGitLab(
        this IServiceCollection services,
        Action<GitLabUpdateOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.Configure(configure);
        return AddGitLab(services);
    }

    private static IServiceCollection AddGitLab(IServiceCollection services)
    {
        services.AddHttpClient(GitLabUpdateSource.HttpClientName, (serviceProvider, client) =>
        {
            GitLabUpdateOptions options = serviceProvider.GetRequiredService<IOptions<GitLabUpdateOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IUpdateSourceProvider, GitLabUpdateSourceProvider>());
        return services;
    }
}
