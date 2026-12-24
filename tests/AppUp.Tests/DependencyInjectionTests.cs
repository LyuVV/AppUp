using AppUp;
using AppUp.Bitbucket;
using AppUp.Gitee;
using AppUp.GitHub;
using AppUp.GitLab;
using AppUp.GitVerse;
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
            options.Source.Kind = "GitHub";
        });
        services.AddAppUpGitHub(github =>
        {
            github.Owner = "octocat";
            github.Repository = "hello";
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
                ["Updater:Source:TimeoutSeconds"] = "45",
            })
            .Build();

        var services = new ServiceCollection();

        services.AddAppUp(configuration);
        services.AddAppUpGitHub(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();

        UpdaterOptions options = provider.GetRequiredService<IOptions<UpdaterOptions>>().Value;
        GitHubUpdateOptions github = provider.GetRequiredService<IOptions<GitHubUpdateOptions>>().Value;
        IUpdater updater = provider.GetRequiredService<IUpdater>();

        Assert.Equal("myapp-", options.TagPrefix);
        Assert.Equal("myapp", options.AssetPrefix);
        Assert.Equal("win-x64", options.Rid);
        Assert.Equal("GitHub", options.Source.Kind);
        Assert.Equal("octocat", github.Owner);
        Assert.Equal("hello", github.Repository);
        Assert.Equal(45, github.TimeoutSeconds);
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
    public void AddAppUp_DefaultKind_ResolvesManifestSource()
    {
        var services = new ServiceCollection();

        services.AddAppUp(options =>
        {
            options.Source.ManifestUrl = new Uri("https://example.com/update.json");
        });

        using ServiceProvider provider = services.BuildServiceProvider();

        IUpdateSource source = provider.GetRequiredService<IUpdateSource>();

        Assert.IsType<ManifestUpdateSource>(source);
    }

    [Fact]
    public void AddAppUp_UnknownKind_ThrowsHelpfulError()
    {
        var services = new ServiceCollection();

        services.AddAppUp(options => options.Source.Kind = "Unknown");

        using ServiceProvider provider = services.BuildServiceProvider();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<IUpdateSource>());
        Assert.Contains("Unknown", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Manifest", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddAppUp_GitHubKindWithoutProvider_ThrowsHelpfulError()
    {
        var services = new ServiceCollection();

        services.AddAppUp(options => options.Source.Kind = "GitHub");

        using ServiceProvider provider = services.BuildServiceProvider();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<IUpdateSource>());
        Assert.Contains("GitHub", exception.Message, StringComparison.Ordinal);
        Assert.Contains("AddAppUpGitHub", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GitHub", typeof(GitHubUpdateSource))]
    [InlineData("GitLab", typeof(GitLabUpdateSource))]
    [InlineData("Bitbucket", typeof(BitbucketUpdateSource))]
    [InlineData("GitVerse", typeof(GitVerseUpdateSource))]
    [InlineData("Gitee", typeof(GiteeUpdateSource))]
    public void ProviderPackages_ResolveSourceFromConfiguration(string kind, Type expectedSourceType)
    {
        Dictionary<string, string?> values = new()
        {
            ["Updater:Source:Kind"] = kind,
        };
        switch (kind)
        {
            case "GitLab":
                values["Updater:Source:Project"] = "group/project";
                break;
            case "Bitbucket":
                values["Updater:Source:Workspace"] = "workspace";
                values["Updater:Source:Repository"] = "repository";
                break;
            default:
                values["Updater:Source:Owner"] = "owner";
                values["Updater:Source:Repository"] = "repository";
                break;
        }

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var services = new ServiceCollection();
        services.AddAppUp(configuration);
        switch (kind)
        {
            case "GitHub":
                services.AddAppUpGitHub(configuration);
                break;
            case "GitLab":
                services.AddAppUpGitLab(configuration);
                break;
            case "Bitbucket":
                services.AddAppUpBitbucket(configuration);
                break;
            case "GitVerse":
                services.AddAppUpGitVerse(configuration);
                break;
            case "Gitee":
                services.AddAppUpGitee(configuration);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        using ServiceProvider provider = services.BuildServiceProvider();

        IUpdateSource source = provider.GetRequiredService<IUpdateSource>();

        Assert.IsType(expectedSourceType, source);
    }

    [Fact]
    public void Updater_IsSingletonAcrossResolutions()
    {
        var services = new ServiceCollection();

        services.AddAppUp(options =>
        {
            options.Source.ManifestUrl = new Uri("https://example.com/update.json");
        });

        using ServiceProvider provider = services.BuildServiceProvider();

        IUpdater first = provider.GetRequiredService<IUpdater>();
        IUpdater second = provider.GetRequiredService<IUpdater>();

        Assert.Same(first, second);
    }

    [Fact]
    public void GitHubProvider_MissingOwnerOrRepository_ThrowsWhenResolverInvoked()
    {
        var services = new ServiceCollection();

        services.AddAppUp(options => options.Source.Kind = "GitHub");
        services.AddAppUpGitHub(_ => { });

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Throws<ArgumentException>(() => provider.GetRequiredService<IUpdateSource>());
    }
}
