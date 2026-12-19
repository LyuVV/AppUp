using System.Runtime.InteropServices;
using AppUp;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class UpdaterTests
{
    private static ReleaseInfo CreateRelease(string tag, params (string Name, string DownloadUrl)[] assets) =>
        new(
            tag,
            $"Release {tag}",
            $"https://github.com/o/r/releases/tag/{tag}",
            "notes",
            false,
            DateTimeOffset.UtcNow,
            assets.Select(asset => new ReleaseAsset(asset.Name, 100, asset.DownloadUrl, "application/zip")).ToList());

    private static Updater CreateUpdater(
        FakeUpdateSource source,
        FakeInstaller? installer = null,
        UpdaterOptions? options = null)
    {
        return new Updater(source, installer ?? new FakeInstaller(), options ?? DefaultOptions(), NullLogger<Updater>.Instance);
    }

    private static UpdaterOptions DefaultOptions() => new()
    {
        CurrentVersion = "1.0.0",
        TagPrefix = "app-",
        AssetPrefix = "app",
        Rid = "win-x64",
    };

    [Fact]
    public void SelectAsset_PrefersRidMatchWithinPrefix()
    {
        var release = CreateRelease(
            "app-2.0.0",
            ("app-2.0.0-linux-x64.zip", "linux"),
            ("app-2.0.0-win-x64.zip", "win-x64"),
            ("unrelated.zip", "x"));

        ReleaseAsset? selected = AssetSelector.SelectAsset(release, "app", "win-x64");

        Assert.NotNull(selected);
        Assert.Equal("app-2.0.0-win-x64.zip", selected!.Name);
    }

    [Fact]
    public void SelectAsset_FallsBackToFirstPrefixAssetWithoutRidMatch()
    {
        var release = CreateRelease(
            "app-2.0.0",
            ("app-2.0.0-linux-x64.zip", "linux"),
            ("app-2.0.0-osx.zip", "osx"));

        ReleaseAsset? selected = AssetSelector.SelectAsset(release, "app", "win-x64");

        Assert.Equal("app-2.0.0-linux-x64.zip", selected!.Name);
    }

    [Fact]
    public void SelectAsset_ReturnsNullWhenPrefixHasNoMatch()
    {
        var release = CreateRelease("app-2.0.0", ("other-2.0.0.zip", "x"));

        Assert.Null(AssetSelector.SelectAsset(release, "app", "win-x64"));
        Assert.Null(AssetSelector.SelectAsset(release, "missing", string.Empty));
    }

    [Fact]
    public void SelectAsset_RequireRidMatch_ReturnsNullOnMiss()
    {
        var release = CreateRelease(
            "app-2.0.0",
            ("app-2.0.0-linux-x64.zip", "linux"),
            ("app-2.0.0-osx.zip", "osx"));

        Assert.Null(AssetSelector.SelectAsset(release, "app", "win-x64", requireRidMatch: true));
    }

    [Fact]
    public void SelectAsset_RequireRidMatch_ReturnsMatchWhenPresent()
    {
        var release = CreateRelease(
            "app-2.0.0",
            ("app-2.0.0-linux-x64.zip", "linux"),
            ("app-2.0.0-win-x64.zip", "win-x64"));

        ReleaseAsset? selected = AssetSelector.SelectAsset(release, "app", "win-x64", requireRidMatch: true);

        Assert.NotNull(selected);
        Assert.Equal("app-2.0.0-win-x64.zip", selected!.Name);
    }

    [Fact]
    public void SelectAsset_WithoutPrefixSelectsFirstAsset()
    {
        var release = CreateRelease("app-2.0.0", ("a.zip", "a"), ("b.zip", "b"));

        Assert.Equal("a.zip", AssetSelector.SelectAsset(release, string.Empty, string.Empty)!.Name);
    }

    [Fact]
    public async Task CheckForUpdates_IgnoresOtherApplicationsTags()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("other-app-9.0.0"),
                CreateRelease("app-2.0.0", ("app-2.0.0-win-x64.zip", "win-x64")),
            },
        };
        var updater = CreateUpdater(source);

        UpdateCheckResult result = await updater.CheckForUpdatesAsync();

        Assert.True(result.Succeeded);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("app-2.0.0", result.LatestRelease!.TagName);
    }

    [Fact]
    public async Task CheckForUpdates_NoAssetForRid_DoesNotReportUpdate()
    {
        var source = new FakeUpdateSource
        {
            Releases = { CreateRelease("app-2.0.0", ("app-2.0.0-linux-x64.zip", "linux")) },
        };
        var updater = CreateUpdater(source);

        UpdateCheckResult result = await updater.CheckForUpdatesAsync();

        Assert.True(result.Succeeded);
        Assert.False(result.IsUpdateAvailable);
        Assert.Contains("RID 'win-x64'", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckForUpdates_AutoDetectsRid_ReportsUpdateWhenAssetMatchesProcessArch()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string rid = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "win-x64",
            Architecture.X86 => "win-x86",
            Architecture.Arm64 => "win-arm64",
            Architecture.Arm => "win-arm",
            _ => string.Empty,
        };
        if (string.IsNullOrWhiteSpace(rid))
        {
            return;
        }

        var source = new FakeUpdateSource
        {
            Releases = { CreateRelease("app-2.0.0", ($"app-2.0.0-{rid}.zip", rid)) },
        };
        var options = DefaultOptions();
        options.Rid = string.Empty;
        var updater = CreateUpdater(source, options: options);

        UpdateCheckResult result = await updater.CheckForUpdatesAsync();

        Assert.True(result.Succeeded);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal($"app-2.0.0-{rid}.zip", result.LatestRelease!.Assets.Single().Name);
    }

    [Fact]
    public async Task CheckForUpdates_ReportsNoUpdateWhenCurrent()
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("app-2.0.0") } };
        var options = DefaultOptions();
        options.CurrentVersion = "2.0.0";
        var updater = CreateUpdater(source, options: options);

        UpdateCheckResult result = await updater.CheckForUpdatesAsync();

        Assert.True(result.Succeeded);
        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public async Task CheckForUpdates_FiltersPrereleasesUnlessEnabled()
    {
        var source = new FakeUpdateSource
        {
            Releases = { CreateRelease("app-2.0.0-rc.1"), CreateRelease("app-2.0.0") },
        };
        var updater = CreateUpdater(source);

        UpdateCheckResult result = await updater.CheckForUpdatesAsync();

        Assert.Equal("app-2.0.0", result.LatestRelease!.TagName);

        var options = DefaultOptions();
        options.IncludePrereleases = true;
        var updaterWithPrereleases = CreateUpdater(new FakeUpdateSource
        {
            Releases = { CreateRelease("app-2.0.0"), CreateRelease("app-2.1.0-rc.1") },
        }, options: options);

        UpdateCheckResult prereleaseResult = await updaterWithPrereleases.CheckForUpdatesAsync();
        Assert.Equal("app-2.1.0-rc.1", prereleaseResult.LatestRelease!.TagName);
    }

    [Fact]
    public async Task CheckForUpdates_SourceFailure_ReturnsFailedResult()
    {
        var source = new FakeUpdateSource { ThrowOnGet = true };
        var updater = CreateUpdater(source);

        UpdateCheckResult result = await updater.CheckForUpdatesAsync();

        Assert.False(result.Succeeded);
        Assert.Contains("source failed", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadLatest_SelectsRidAssetAndWritesDestination()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease(
                    "app-2.0.0",
                    ("app-2.0.0-linux-x64.zip", "linux"),
                    ("app-2.0.0-win-x64.zip", "win-x64")),
            },
        };
        var updater = CreateUpdater(source);
        string destination = Path.Combine(Path.GetTempPath(), $"latest-{Guid.NewGuid():N}.zip");

        DownloadResult result = await updater.DownloadLatestAsync(destination);

        Assert.True(result.Succeeded);
        Assert.Equal(destination, result.FilePath);
        Assert.Equal(["app-2.0.0-win-x64.zip"], source.DownloadedAssetNames);
        Assert.Equal("payload", await File.ReadAllTextAsync(destination));
        File.Delete(destination);
    }

    [Fact]
    public async Task DownloadLatest_ReturnsDownloadedUpdateContext()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease(
                    "app-2.0.0",
                    ("app-2.0.0-linux-x64.zip", "linux"),
                    ("app-2.0.0-win-x64.zip", "win-x64")),
            },
        };
        var updater = CreateUpdater(source);
        string destination = Path.Combine(Path.GetTempPath(), $"latest-update-{Guid.NewGuid():N}.zip");

        try
        {
            DownloadResult result = await updater.DownloadLatestAsync(destination);

            Assert.True(result.Succeeded);
            DownloadedUpdate? update = result.Update;
            Assert.NotNull(update);
            Assert.Equal("app-2.0.0", update!.Release.TagName);
            Assert.Equal("app-2.0.0-win-x64.zip", update.Asset.Name);
            Assert.Equal(destination, update.FilePath);
            Assert.Equal(destination, result.FilePath);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task Download_ReturnsDownloadedUpdateForRequestedVersion()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("app-3.0.0", ("app-3.0.0-win-x64.zip", "new")),
                CreateRelease(
                    "app-2.0.0",
                    ("app-2.0.0-linux-x64.zip", "linux"),
                    ("app-2.0.0-win-x64.zip", "win-x64")),
            },
        };
        var updater = CreateUpdater(source);
        string destination = Path.Combine(Path.GetTempPath(), $"versioned-update-{Guid.NewGuid():N}.zip");

        try
        {
            DownloadResult result = await updater.DownloadAsync("2.0.0", destination);

            Assert.True(result.Succeeded);
            DownloadedUpdate? update = result.Update;
            Assert.NotNull(update);
            Assert.Equal("app-2.0.0", update!.Release.TagName);
            Assert.Equal("app-2.0.0-win-x64.zip", update.Asset.Name);
            Assert.Equal(destination, update.FilePath);
            Assert.Equal(["app-2.0.0-win-x64.zip"], source.DownloadedAssetNames);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Fact]
    public void DownloadResult_SuccessWithUpdate_CarriesUpdateContext()
    {
        ReleaseInfo release = CreateRelease("app-2.0.0", ("app-2.0.0-win-x64.zip", "win-x64"));
        var update = new DownloadedUpdate(release, release.Assets[0], "C:\\temp\\app.zip");

        DownloadResult result = DownloadResult.Success(update);

        Assert.True(result.Succeeded);
        Assert.Equal("C:\\temp\\app.zip", result.FilePath);
        Assert.Null(result.Error);
        Assert.Same(update, result.Update);
        Assert.Throws<ArgumentNullException>(() => DownloadResult.Success((DownloadedUpdate)null!));
    }

    [Fact]
    public async Task DownloadLatest_NoMatchingAsset_ReturnsFailed()
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("app-2.0.0", ("other.zip", "x")) } };
        var updater = CreateUpdater(source);

        DownloadResult result = await updater.DownloadLatestAsync();

        Assert.False(result.Succeeded);
        Assert.Null(result.Update);
        Assert.Contains("asset", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadLatest_NoApplicableRelease_ReturnsFailed()
    {
        var updater = CreateUpdater(new FakeUpdateSource());

        DownloadResult result = await updater.DownloadLatestAsync();

        Assert.False(result.Succeeded);
        Assert.Contains("release", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("app-2.0.0")]
    [InlineData("2.0.0")]
    public async Task Download_MatchesExactVersion(string requestedVersion)
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("app-2.0.0", ("app-2.0.0.zip", "x")) } };
        var updater = CreateUpdater(source);

        DownloadResult result = await updater.DownloadAsync(requestedVersion);

        Assert.True(result.Succeeded);
        Assert.Equal(["app-2.0.0.zip"], source.DownloadedAssetNames);
    }

    [Fact]
    public async Task Download_VersionNotFound_ReturnsFailed()
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("app-2.0.0") } };
        var updater = CreateUpdater(source);

        DownloadResult result = await updater.DownloadAsync("9.9.9");

        Assert.False(result.Succeeded);
        Assert.Contains("not found", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Update_HappyPath_InstallsAndUsesConfiguredRestart()
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("app-2.0.0", ("app-2.0.0.zip", "x")) } };
        var installer = new FakeInstaller();
        var options = DefaultOptions();
        options.AutoRestart = false;
        var updater = CreateUpdater(source, installer, options);

        UpdateCheckResult result = await updater.UpdateAsync();

        Assert.True(result.Succeeded);
        Assert.True(result.IsUpdateAvailable);
        DownloadedUpdate installed = Assert.Single(installer.Installed);
        Assert.Equal("app-2.0.0", installed.Release.TagName);
        Assert.False(Assert.Single(installer.RestartFlags));
        Assert.Equal("app-2.0.0.zip", installed.Asset.Name);
    }

    [Fact]
    public async Task Update_RestartDefaultsToTrue()
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("app-2.0.0", ("app-2.0.0.zip", "x")) } };
        var installer = new FakeInstaller();
        var updater = CreateUpdater(source, installer);

        await updater.UpdateAsync();

        Assert.True(Assert.Single(installer.RestartFlags));
    }

    [Fact]
    public async Task Update_AlreadyCurrent_DoesNotInstall()
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("app-2.0.0") } };
        var installer = new FakeInstaller();
        var options = DefaultOptions();
        options.CurrentVersion = "3.0.0";
        var updater = CreateUpdater(source, installer, options);

        UpdateCheckResult result = await updater.UpdateAsync();

        Assert.True(result.Succeeded);
        Assert.False(result.IsUpdateAvailable);
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task Update_DownloadFailure_ReturnsFailed()
    {
        var source = new FakeUpdateSource
        {
            Releases = { CreateRelease("app-2.0.0", ("app-2.0.0.zip", "x")) },
            NextDownloadResult = DownloadResult.Failed("download broke"),
        };
        var installer = new FakeInstaller();
        var updater = CreateUpdater(source, installer);

        UpdateCheckResult result = await updater.UpdateAsync();

        Assert.False(result.Succeeded);
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task Update_EmptyCurrentVersion_InstallsLatest()
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("app-2.0.0", ("app-2.0.0.zip", "x")) } };
        var installer = new FakeInstaller();
        var options = DefaultOptions();
        options.CurrentVersion = string.Empty;
        var updater = CreateUpdater(source, installer, options);

        UpdateCheckResult result = await updater.UpdateAsync();

        Assert.True(result.IsUpdateAvailable);
        Assert.Single(installer.Installed);
    }
}