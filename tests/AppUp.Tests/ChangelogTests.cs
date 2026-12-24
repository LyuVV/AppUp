using AppUp;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp.Tests;

public sealed class ChangelogTests
{
    private static ReleaseInfo CreateRelease(string tag, string notes, bool isPrerelease = false) =>
        new(
            tag,
            $"Release {tag}",
            $"https://example.com/releases/{tag}",
            notes,
            isPrerelease,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            []);

    private static Updater CreateUpdater(
        FakeUpdateSource source,
        string currentVersion = "1.0.0",
        string tagPrefix = "app-",
        bool includePrereleases = false)
    {
        var options = new UpdaterOptions
        {
            CurrentVersion = currentVersion,
            TagPrefix = tagPrefix,
            IncludePrereleases = includePrereleases,
        };

        return new Updater(source, new FakeInstaller(), options, NullLogger<Updater>.Instance);
    }

    [Fact]
    public async Task GetChangelog_ReturnsNewerReleasesNewestFirst()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("other-app-9.0.0", "Other application"),
                CreateRelease("app-1.1.0", "Notes 1.1"),
                CreateRelease("app-not-a-version", "Not a release"),
                CreateRelease("app-1.0.0", "Notes 1.0"),
                CreateRelease("app-1.2.0", "Notes 1.2"),
            },
        };
        Updater updater = CreateUpdater(source);

        ChangelogResult result = await updater.GetChangelogAsync();

        Assert.True(result.Succeeded);
        Assert.Equal("1.0.0", result.CurrentVersion);
        Assert.Null(result.Error);
        Assert.Equal(["1.2.0", "1.1.0"], result.Entries.Select(entry => entry.Version.ToString()));
        Assert.Equal(["Notes 1.2", "Notes 1.1"], result.Entries.Select(entry => entry.Notes));
        ChangelogEntry newest = result.Entries[0];
        Assert.Equal("app-1.2.0", newest.TagName);
        Assert.Equal("Release app-1.2.0", newest.Name);
        Assert.Equal("https://example.com/releases/app-1.2.0", newest.HtmlUrl);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), newest.PublishedAt);
        Assert.False(newest.IsPrerelease);
    }

    [Fact]
    public async Task GetChangelog_IncludesEveryVersionUpToLatest()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("app-1.3.0", "Notes 1.3"),
                CreateRelease("app-1.2.0", "Notes 1.2"),
                CreateRelease("app-1.1.0", "Notes 1.1"),
                CreateRelease("app-1.0.0", "Notes 1.0"),
            },
        };
        Updater updater = CreateUpdater(source);

        ChangelogResult result = await updater.GetChangelogAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(["1.3.0", "1.2.0", "1.1.0"], result.Entries.Select(entry => entry.Version.ToString()));
    }

    [Fact]
    public async Task GetChangelog_NoNewerReleases_ReturnsEmptySuccess()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("app-1.0.0", "Notes 1.0"),
                CreateRelease("app-0.9.0", "Notes 0.9"),
            },
        };
        Updater updater = CreateUpdater(source);

        ChangelogResult result = await updater.GetChangelogAsync();

        Assert.True(result.Succeeded);
        Assert.Empty(result.Entries);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task GetChangelog_NoApplicableReleases_ReturnsEmptySuccess()
    {
        var source = new FakeUpdateSource { Releases = { CreateRelease("other-app-2.0.0", "Other") } };
        Updater updater = CreateUpdater(source);

        ChangelogResult result = await updater.GetChangelogAsync();

        Assert.True(result.Succeeded);
        Assert.Empty(result.Entries);
    }

    [Fact]
    public async Task GetChangelog_FiltersPrereleasesUnlessEnabled()
    {
        var releases = new[]
        {
            CreateRelease("app-1.2.0-rc.1", "Notes 1.2 RC", isPrerelease: true),
            CreateRelease("app-1.1.0", "Notes 1.1"),
            CreateRelease("app-1.1.0-rc.1", "Notes 1.1 RC", isPrerelease: true),
            CreateRelease("app-1.0.0", "Notes 1.0"),
        };
        var source = new FakeUpdateSource { Releases = releases.ToList() };

        ChangelogResult stableOnly = await CreateUpdater(source).GetChangelogAsync();
        ChangelogResult withPrereleases = await CreateUpdater(source, includePrereleases: true).GetChangelogAsync();

        Assert.Equal(["1.1.0"], stableOnly.Entries.Select(entry => entry.Version.ToString()));
        Assert.Equal(
            ["1.2.0-rc.1", "1.1.0", "1.1.0-rc.1"],
            withPrereleases.Entries.Select(entry => entry.Version.ToString()));
    }

    [Fact]
    public async Task GetChangelog_EmptyCurrentVersion_ReturnsAllApplicableReleases()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("app-1.2.0", "Notes 1.2"),
                CreateRelease("app-1.1.0", "Notes 1.1"),
                CreateRelease("other-app-9.0.0", "Other"),
            },
        };
        Updater updater = CreateUpdater(source, currentVersion: string.Empty);

        ChangelogResult result = await updater.GetChangelogAsync();

        Assert.Equal("", result.CurrentVersion);
        Assert.Equal(["1.2.0", "1.1.0"], result.Entries.Select(entry => entry.Version.ToString()));
    }

    [Fact]
    public async Task GetChangelog_UnparseableCurrentVersion_IncludesAllApplicableReleases()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("app-1.2.0", "Notes 1.2"),
                CreateRelease("app-1.1.0", "Notes 1.1"),
            },
        };
        Updater updater = CreateUpdater(source, currentVersion: "dev");

        ChangelogResult result = await updater.GetChangelogAsync();

        Assert.Equal(["1.2.0", "1.1.0"], result.Entries.Select(entry => entry.Version.ToString()));
    }

    [Fact]
    public async Task GetChangelog_DuplicateVersion_ReturnsOneEntry()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("app-1.2.0", "First notes"),
                CreateRelease("app-1.2.0", "Second notes"),
            },
        };
        Updater updater = CreateUpdater(source);

        ChangelogResult result = await updater.GetChangelogAsync();

        ChangelogEntry entry = Assert.Single(result.Entries);
        Assert.Equal("First notes", entry.Notes);
    }

    [Fact]
    public async Task GetChangelog_WithoutTagPrefix_ReturnsPrefixedRelease()
    {
        var source = new FakeUpdateSource
        {
            Releases =
            {
                CreateRelease("v1.2.0", "Notes 1.2"),
                CreateRelease("app-9.0.0", "Invalid version"),
            },
        };
        Updater updater = CreateUpdater(source, currentVersion: "1.0.0", tagPrefix: string.Empty);

        ChangelogResult result = await updater.GetChangelogAsync();

        ChangelogEntry entry = Assert.Single(result.Entries);
        Assert.Equal("1.2.0", entry.Version.ToString());
        Assert.Equal("v1.2.0", entry.TagName);
    }

    [Fact]
    public async Task GetChangelog_SourceFailure_ReturnsFailedResult()
    {
        var source = new FakeUpdateSource { ThrowOnGet = true };
        Updater updater = CreateUpdater(source);

        ChangelogResult result = await updater.GetChangelogAsync();

        Assert.False(result.Succeeded);
        Assert.Empty(result.Entries);
        Assert.Contains("source failed", result.Error, StringComparison.OrdinalIgnoreCase);
    }
}
