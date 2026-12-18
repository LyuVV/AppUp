namespace AppUp;

/// <summary>
/// A strict Semantic Versioning 2.0.0 implementation.
/// Parsing tolerates an optional leading "v" or "V" prefix, which is common for Git tags.
/// </summary>
public readonly struct SemanticVersion : IEquatable<SemanticVersion>, IComparable<SemanticVersion>
{
    /// <summary>Gets the major version number.</summary>
    public int Major { get; }

    /// <summary>Gets the minor version number.</summary>
    public int Minor { get; }

    /// <summary>Gets the patch version number.</summary>
    public int Patch { get; }

    /// <summary>Gets the pre-release identifiers, if any.</summary>
    public IReadOnlyList<string> PreRelease { get; }

    /// <summary>Gets the build metadata, if any. Build metadata is ignored during comparison.</summary>
    public string? BuildMetadata { get; }

    /// <summary>Gets a value indicating whether the version has a pre-release component.</summary>
    public bool HasPreRelease => PreRelease.Count != 0;

    private SemanticVersion(int major, int minor, int patch, IReadOnlyList<string> preRelease, string? buildMetadata)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = preRelease;
        BuildMetadata = buildMetadata;
    }

    /// <summary>
    /// Tries to parse a semantic version. An optional leading "v" or "V" prefix is stripped.
    /// </summary>
    /// <param name="text">The raw version text, e.g. "v1.2.3-alpha.1+build5".</param>
    /// <param name="version">The parsed version when parsing succeeds; otherwise <see langword="default"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="text"/> is a valid semantic version.</returns>
    public static bool TryParse(string? text, out SemanticVersion version)
    {
        version = default;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string value = text.Trim();
        if (value.Length > 1 && (value[0] == 'v' || value[0] == 'V'))
        {
            value = value.Substring(1);
        }

        string? buildMetadata = null;
        int plusIndex = value.IndexOf('+');
        if (plusIndex >= 0)
        {
            buildMetadata = value[(plusIndex + 1)..];
            value = value[..plusIndex];
            if (buildMetadata.Length == 0 || !IsValidIdentifierList(buildMetadata))
            {
                return false;
            }
        }

        string? preRelease = null;
        int hyphenIndex = value.IndexOf('-');
        if (hyphenIndex >= 0)
        {
            preRelease = value[(hyphenIndex + 1)..];
            value = value[..hyphenIndex];
            if (preRelease.Length == 0 || !IsValidIdentifierList(preRelease))
            {
                return false;
            }
        }

        string[] core = value.Split('.');
        if (core.Length != 3
            || !TryParseNumericIdentifier(core[0], out int major)
            || !TryParseNumericIdentifier(core[1], out int minor)
            || !TryParseNumericIdentifier(core[2], out int patch))
        {
            return false;
        }

        string[] preReleaseIdentifiers = preRelease is null ? [] : preRelease.Split('.');
        version = new SemanticVersion(major, minor, patch, preReleaseIdentifiers, buildMetadata);
        return true;
    }

    /// <summary>
    /// Parses a semantic version string.
    /// </summary>
    /// <exception cref="FormatException">The given text is not a valid semantic version.</exception>
    public static SemanticVersion Parse(string value)
    {
        return TryParse(value, out SemanticVersion version)
            ? version
            : throw new FormatException($"'{value}' is not a valid semantic version.");
    }

    /// <inheritdoc />
    public int CompareTo(SemanticVersion other)
    {
        int result = Major.CompareTo(other.Major);
        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);
        if (result != 0)
        {
            return result;
        }

        result = Patch.CompareTo(other.Patch);
        if (result != 0)
        {
            return result;
        }

        if (PreRelease.Count == 0 && other.PreRelease.Count == 0)
        {
            return 0;
        }

        if (PreRelease.Count == 0)
        {
            return 1;
        }

        if (other.PreRelease.Count == 0)
        {
            return -1;
        }

        int count = Math.Min(PreRelease.Count, other.PreRelease.Count);
        for (int i = 0; i < count; i++)
        {
            result = CompareIdentifier(PreRelease[i], other.PreRelease[i]);
            if (result != 0)
            {
                return result;
            }
        }

        return PreRelease.Count.CompareTo(other.PreRelease.Count);
    }

    /// <inheritdoc />
    public bool Equals(SemanticVersion other) => CompareTo(other) == 0;

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is SemanticVersion other && Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(Major, Minor, Patch, string.Join('.', PreRelease));
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var builder = new System.Text.StringBuilder();
        builder.Append(Major).Append('.').Append(Minor).Append('.').Append(Patch);
        if (PreRelease.Count > 0)
        {
            builder.Append('-').Append(string.Join('.', PreRelease));
        }

        if (BuildMetadata is not null)
        {
            builder.Append('+').Append(BuildMetadata);
        }

        return builder.ToString();
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="left"/> is newer than <paramref name="right"/>.</summary>
    public static bool operator >(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) > 0;

    /// <summary>Returns <see langword="true"/> when <paramref name="left"/> is older or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) <= 0;

    /// <summary>Returns <see langword="true"/> when <paramref name="left"/> is older than <paramref name="right"/>.</summary>
    public static bool operator <(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) < 0;

    /// <summary>Returns <see langword="true"/> when <paramref name="left"/> is newer or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) >= 0;

    /// <summary>Returns <see langword="true"/> when both versions have equal precedence (build metadata is ignored).</summary>
    public static bool operator ==(SemanticVersion left, SemanticVersion right) => left.Equals(right);

    /// <summary>Returns <see langword="true"/> when the versions differ in precedence.</summary>
    public static bool operator !=(SemanticVersion left, SemanticVersion right) => !left.Equals(right);

    private static bool TryParseNumericIdentifier(string value, out int number)
    {
        number = 0;
        if (value.Length == 0 || (value.Length > 1 && value[0] == '0'))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return int.TryParse(value, out number);
    }

    private static bool IsValidIdentifierList(string value)
    {
        foreach (string identifier in value.Split('.'))
        {
            if (identifier.Length == 0)
            {
                return false;
            }

            bool numeric = identifier.All(char.IsAsciiDigit);
            if (numeric && identifier.Length > 1 && identifier[0] == '0')
            {
                return false;
            }

            foreach (char c in identifier)
            {
                if (!(char.IsAsciiLetterOrDigit(c) || c == '-'))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static int CompareIdentifier(string left, string right)
    {
        bool leftNumeric = left.All(char.IsAsciiDigit);
        bool rightNumeric = right.All(char.IsAsciiDigit);

        if (leftNumeric && rightNumeric)
        {
            // Validated numerics never have leading zeros, so length comparison is safe.
            int lengthComparison = left.Length.CompareTo(right.Length);
            return lengthComparison != 0 ? lengthComparison : string.CompareOrdinal(left, right);
        }

        if (leftNumeric)
        {
            return -1; // Numeric identifiers always have lower precedence than alphanumeric ones.
        }

        if (rightNumeric)
        {
            return 1;
        }

        return string.CompareOrdinal(left, right);
    }
}