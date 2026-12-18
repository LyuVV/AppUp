using AppUp;

namespace AppUp.Tests;

public sealed class SemanticVersionTests
{
    public static TheoryData<string, int, int, int, string[]?> ValidVersions => new()
    {
        { "1.2.3", 1, 2, 3, null },
        { "v1.2.3", 1, 2, 3, null },
        { "V10.20.30", 10, 20, 30, null },
        { "0.0.0", 0, 0, 0, null },
        { "1.2.3-alpha", 1, 2, 3, new[] { "alpha" } },
        { "1.2.3-alpha.1.beta", 1, 2, 3, new[] { "alpha", "1", "beta" } },
        { "1.2.3-0", 1, 2, 3, new[] { "0" } },
        { "1.2.3+build.5", 1, 2, 3, null },
        { "v1.2.3-alpha.1+build.5", 1, 2, 3, new[] { "alpha", "1" } },
        { "1.2.3-rc.1", 1, 2, 3, new[] { "rc", "1" } },
    };

    [Theory]
    [MemberData(nameof(ValidVersions))]
    public void Parse_ValidVersions_Succeeds(string text, int major, int minor, int patch, string[]? preRelease)
    {
        bool parsed = SemanticVersion.TryParse(text, out SemanticVersion version);

        Assert.True(parsed);
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(patch, version.Patch);
        Assert.Equal(preRelease ?? [], version.PreRelease);
        Assert.Equal(preRelease != null, version.HasPreRelease);
    }

    public static TheoryData<string> InvalidVersions => new()
    {
        { null! }, { "" }, { " " }, { "1" }, { "1.2" }, { "1.2.3.4" },
        { "a.b.c" }, { "1..3" }, { "01.2.3" }, { "1.02.3" }, { "1.2.03" },
        { "1.2.3-" }, { "1.2.3-alpha..1" }, { "1.2.3-alpha.." },
        { "1.2.3-01" }, { "1.2.3+" }, { "1.2.3+meta..x" },
        { "1.2.3 alpha" }, { "1.2.3.4.5" }, { "999999999999999999999.0.1" },
        { "v" }, { "V1.2" },
    };

    [Theory]
    [MemberData(nameof(InvalidVersions))]
    public void Parse_InvalidVersions_Fails(string? text)
    {
        Assert.False(SemanticVersion.TryParse(text, out _));
    }

    public static TheoryData<string, string> VersionOrder => new()
    {
        { "1.0.0", "1.0.0" },
        { "v1.0.0", "1.0.0" },
        { "1.2.3", "1.2.2" },
        { "2.0.0", "1.9.9" },
        { "1.2.3-beta", "1.2.3-alpha" },
        { "1.2.3", "1.2.3-rc.1" },
        { "1.2.3-rc.1", "1.2.3-rc.0" },
        { "1.2.3-alpha.10", "1.2.3-alpha.9" },
        { "1.2.3-alpha.1", "1.2.3-alpha" },
        { "1.2.3-alpha", "1.2.3-1" },
        { "1.2.3-b", "1.2.3-alpha" },
        { "1.2.3+build.100", "1.2.3+build.2" },
        { "1.0.0", "0.9.0" },
    };

    [Theory]
    [MemberData(nameof(VersionOrder))]
    public void CompareTo_NewerIsGreaterThanOrEqual(string newer, string older)
    {
        SemanticVersion newerVersion = SemanticVersion.Parse(newer);
        SemanticVersion olderVersion = SemanticVersion.Parse(older);

        Assert.True(newerVersion.CompareTo(olderVersion) >= 0);
        Assert.True(olderVersion.CompareTo(newerVersion) <= 0);
    }

    [Theory]
    [MemberData(nameof(VersionOrder))]
    public void Operators_Compare_Correctly(string left, string right)
    {
        SemanticVersion versionLeft = SemanticVersion.Parse(left);
        SemanticVersion versionRight = SemanticVersion.Parse(right);

        int expected = versionLeft.CompareTo(versionRight);
        Assert.Equal(expected >= 1, versionLeft > versionRight);
        Assert.Equal(expected == 0, versionLeft == versionRight);
        Assert.Equal(expected == -1, versionLeft < versionRight);
        Assert.Equal(expected >= 0, versionLeft >= versionRight);
        Assert.Equal(expected <= 0, versionLeft <= versionRight);
    }

    [Fact]
    public void Equality_IgnoresBuildMetadataButNotPrerelease()
    {
        Assert.Equal(SemanticVersion.Parse("1.0.0+build.100"), SemanticVersion.Parse("1.0.0+build.2"));
        Assert.NotEqual(SemanticVersion.Parse("1.0.0-alpha"), SemanticVersion.Parse("1.0.0"));
        Assert.NotEqual(SemanticVersion.Parse("1.0.1"), SemanticVersion.Parse("1.0.0"));
    }

    [Fact]
    public void PrereleaseSort_ChoosesStableOverPrereleaseAtSameCore()
    {
        SemanticVersion stable = SemanticVersion.Parse("1.0.0");
        SemanticVersion prerelease = SemanticVersion.Parse("1.0.0-rc.1");

        Assert.True(stable.CompareTo(prerelease) > 0);
        Assert.True(prerelease.CompareTo(stable) < 0);
    }

    [Fact]
    public void Parse_ThrowsForInvalidInput()
    {
        Assert.Throws<FormatException>(() => SemanticVersion.Parse("not-a-version"));
    }

    [Fact]
    public void ToString_RoundTrips()
    {
        const string text = "v1.2.3-alpha.1+build.7";
        string printed = SemanticVersion.Parse(text).ToString();

        Assert.Equal("1.2.3-alpha.1+build.7", printed);
        Assert.Equal(SemanticVersion.Parse(printed), SemanticVersion.Parse(text));
    }

    [Fact]
    public void GetHashCode_IsConsistent()
    {
        SemanticVersion a = SemanticVersion.Parse("1.2.3-rc.1");
        SemanticVersion b = SemanticVersion.Parse("v1.2.3-rc.1");

        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }
}