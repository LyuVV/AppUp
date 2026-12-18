using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http;

namespace AppUp;

/// <summary>Dependency injection registrations for the updater.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Registers <see cref="IUpdateSource"/>, <see cref="IUpdateInstaller"/> and <see cref="IUpdater"/>.</summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configuration">The configuration to bind the "Updater" section from.</param>
    public static IServiceCollection AddAppUp(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<UpdaterOptions>()
            .Bind(configuration.GetSection(UpdaterOptions.SectionName));

        AddCore(services);
        return services;
    }

    /// <summary>Registers <see cref="IUpdateSource"/>, <see cref="IUpdateInstaller"/> and <see cref="IUpdater"/>.</summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="configure">Configuration callback for <see cref="UpdaterOptions"/>.</param>
    public static IServiceCollection AddAppUp(
        this IServiceCollection services,
        Action<UpdaterOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.Configure(configure);
        AddCore(services);
        return services;
    }

    private static void AddCore(IServiceCollection services)
    {
        services.AddHttpClient("AppUp.GitHub");
        services.AddHttpClient("AppUp.Manifest");

        services.AddSingleton<IUpdateSource>(serviceProvider =>
        {
            UpdaterOptions options = serviceProvider.GetRequiredService<IOptions<UpdaterOptions>>().Value;
            IHttpClientFactory factory = serviceProvider.GetRequiredService<IHttpClientFactory>();
            return CreateSource(options, factory, serviceProvider);
        });

        services.AddSingleton<IUpdateInstaller>(serviceProvider =>
        {
            UpdaterOptions options = serviceProvider.GetRequiredService<IOptions<UpdaterOptions>>().Value;
            ILogger<WindowsUpdateInstaller>? logger = serviceProvider.GetService<ILogger<WindowsUpdateInstaller>>();
            return new WindowsUpdateInstaller(options, logger);
        });

        services.AddSingleton<IUpdater>(serviceProvider =>
        {
            UpdaterOptions options = serviceProvider.GetRequiredService<IOptions<UpdaterOptions>>().Value;
            ILogger<Updater>? logger = serviceProvider.GetService<ILogger<Updater>>();
            return new Updater(
                serviceProvider.GetRequiredService<IUpdateSource>(),
                serviceProvider.GetRequiredService<IUpdateInstaller>(),
                options,
                logger);
        });
    }

    private static IUpdateSource CreateSource(
        UpdaterOptions options,
        IHttpClientFactory factory,
        IServiceProvider serviceProvider)
    {
        HttpClient client = factory.CreateClient(options.Source.Kind switch
        {
            UpdateSourceKind.Manifest => "AppUp.Manifest",
            _ => "AppUp.GitHub",
        });

        return options.Source.Kind switch
        {
            UpdateSourceKind.Manifest => (IUpdateSource)new ManifestUpdateSource(
                options.Source,
                client,
                serviceProvider.GetService<ILogger<ManifestUpdateSource>>()),
            UpdateSourceKind.GitHub => new GitHubUpdateSource(
                options.Source,
                client,
                serviceProvider.GetService<ILogger<GitHubUpdateSource>>()),
            _ => throw new InvalidOperationException($"Unsupported source kind '{options.Source.Kind}'."),
        };
    }
}