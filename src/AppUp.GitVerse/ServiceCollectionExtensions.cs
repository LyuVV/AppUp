using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AppUp.GitVerse;

/// <summary>Dependency injection registrations for the GitVerse update source.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the GitVerse update source provider and binds <see cref="GitVerseUpdateOptions"/>
    /// from the "Updater:Source" section of <paramref name="configuration"/>.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configuration">The root configuration containing the "Updater" section.</param>
    public static IServiceCollection AddAppUpGitVerse(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<GitVerseUpdateOptions>(
            configuration.GetSection($"{UpdaterOptions.SectionName}:Source"));
        return AddGitVerse(services);
    }

    /// <summary>
    /// Registers the GitVerse update source provider and configures <see cref="GitVerseUpdateOptions"/> in code.
    /// Set <c>UpdaterOptions.Source.Kind = "GitVerse"</c> when registering AppUp.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configure">Configuration callback for <see cref="GitVerseUpdateOptions"/>.</param>
    public static IServiceCollection AddAppUpGitVerse(
        this IServiceCollection services,
        Action<GitVerseUpdateOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.Configure(configure);
        return AddGitVerse(services);
    }

    private static IServiceCollection AddGitVerse(IServiceCollection services)
    {
        services.AddHttpClient(GitVerseUpdateSource.HttpClientName, (serviceProvider, client) =>
        {
            GitVerseUpdateOptions options = serviceProvider.GetRequiredService<IOptions<GitVerseUpdateOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IUpdateSourceProvider, GitVerseUpdateSourceProvider>());
        return services;
    }
}
