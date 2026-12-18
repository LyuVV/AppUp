using AppUp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AppUp.Tests;

public sealed class DependencyInjectionTests
{
    [Fact]
    public void AddAppUp_WithCodeConfiguration_ResolvesServices()
    {
        var services = new ServiceCollection();

        services.AddAppUp(options =>
        {
            options.CurrentVersion = "1.0.0";
            options.TagPrefix = "app-";
            options.AssetPrefix = "app";
            options.Rid = "win-x64";
            options.Source.Owner = "octocat";
            options.Source.Repository = "hello";
        });

        using ServiceProvider provider = services.BuildServiceProvider();

        IUpdater updater = provider.GetRequiredService<IUpdater>();
        IUpdateSource source = provider.GetRequiredService<IUpdateSource>();
        IUpdateInstaller installer = provider.GetRequiredService<IUpdateInstaller>();

        Assert.IsType<Updater>(updater);
        Assert.IsType<GitHubUpdateSource>(source);
        Assert.IsType<WindowsUpdateInstaller>(installer);
    }

    [Fact]
    public void AddAppUp_WithConfigurationSection_BindsOptions()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Updater:CurrentVersion"] = "1.0.0",
                ["Updater:TagPrefix"] = "myapp-",
                ["Updater:AssetPrefix"] = "myapp",
                ["Updater:Rid"] = "win-x64",
                ["Updater:Source:Kind"] = "GitHub",
                ["Updater:Source:Owner"] = "octocat",
                ["Updater:Source:Repository"] = "hello",
            })
            .Build();

        var services = new ServiceCollection();

        services.AddAppUp(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();

        UpdaterOptions options = provider.GetRequiredService<IOptions<UpdaterOptions>>().Value;
        IUpdater updater = provider.GetRequiredService<IUpdater>();

        Assert.Equal("myapp-", options.TagPrefix);
        Assert.Equal("myapp", options.AssetPrefix);
        Assert.Equal("win-x64", options.Rid);
        Assert.Equal("octocat", options.Source.Owner);
        Assert.Equal("hello", options.Source.Repository);
        Assert.IsType<Updater>(updater);
    }

    [Fact]
    public void AddAppUp_ManifestKind_ResolvesManifestSource()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Updater:CurrentVersion"] = "1.0.0",
                ["Updater:Source:Kind"] = "Manifest",
                ["Updater:Source:ManifestUrl"] = "https://example.com/update.json",
            })
            .Build();

        var services = new ServiceCollection();

        services.AddAppUp(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();

        IUpdateSource source = provider.GetRequiredService<IUpdateSource>();

        Assert.IsType<ManifestUpdateSource>(source);
    }

    [Fact]
    public void Updater_IsSingletonAcrossResolutions()
    {
        var services = new ServiceCollection();

        services.AddAppUp(options =>
        {
            options.Source.Owner = "octocat";
            options.Source.Repository = "hello";
        });

        using ServiceProvider provider = services.BuildServiceProvider();

        IUpdater first = provider.GetRequiredService<IUpdater>();
        IUpdater second = provider.GetRequiredService<IUpdater>();

        Assert.Same(first, second);
    }

    [Fact]
    public void MissingOwnerOrRepository_ThrowsWhenResolverInvoked()
    {
        var services = new ServiceCollection();

        services.AddAppUp(_ => { });

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.ThrowsAny<Exception>(() => provider.GetRequiredService<IUpdateSource>());
    }
}