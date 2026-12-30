using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
        services.AddHttpClient(ManifestUpdateSourceProvider.HttpClientName, (serviceProvider, client) =>
        {
            UpdaterOptions options = serviceProvider.GetRequiredService<IOptions<UpdaterOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.Source.TimeoutSeconds));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IUpdateSourceProvider, ManifestUpdateSourceProvider>());

        services.AddSingleton<IUpdateSource>(serviceProvider =>
        {
            UpdaterOptions options = serviceProvider.GetRequiredService<IOptions<UpdaterOptions>>().Value;
            return CreateSource(options, serviceProvider);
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

    private static IUpdateSource CreateSource(UpdaterOptions options, IServiceProvider serviceProvider)
    {
        string kind = options.Source.Kind?.Trim() ?? string.Empty;
        IReadOnlyList<IUpdateSourceProvider> providers = serviceProvider.GetServices<IUpdateSourceProvider>().ToList();
        IUpdateSourceProvider? provider = providers.FirstOrDefault(candidate =>
            string.Equals(candidate.Kind, kind, StringComparison.OrdinalIgnoreCase));

        if (provider is null)
        {
            string registered = providers.Count == 0
                ? "none"
                : string.Join(", ", providers.Select(candidate => candidate.Kind).Distinct(StringComparer.OrdinalIgnoreCase));
            string message = string.IsNullOrWhiteSpace(kind)
                ? $"No update source kind is configured. Set 'Updater:Source:Kind'. Registered providers: {registered}."
                : $"No update source provider is registered for kind '{kind}'. Register the provider package (for example AddAppUpGitHub, AddAppUpGitLab, AddAppUpBitbucket, AddAppUpGitVerse, AddAppUpGitee or AddAppUpOwnHub). Registered providers: {registered}.";
            throw new InvalidOperationException(message);
        }

        return provider.Create(serviceProvider);
    }
}
