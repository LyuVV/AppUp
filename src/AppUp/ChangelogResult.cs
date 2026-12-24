namespace AppUp;

/// <summary>The outcome of a changelog request.</summary>
/// <param name="Succeeded">Whether the changelog was loaded without transport or API errors.</param>
/// <param name="CurrentVersion">The version the changelog starts after.</param>
/// <param name="Entries">Releases newer than the current version, ordered from newest to oldest.</param>
/// <param name="Error">An error message on failure.</param>
public sealed record ChangelogResult(
    bool Succeeded,
    string CurrentVersion,
    IReadOnlyList<ChangelogEntry> Entries,
    string? Error)
{
    /// <summary>Creates a successful changelog result.</summary>
    public static ChangelogResult Success(string currentVersion, IReadOnlyList<ChangelogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return new(true, currentVersion, entries, null);
    }

    /// <summary>Creates a failed changelog result carrying an error message.</summary>
    public static ChangelogResult Failed(string error) => new(false, string.Empty, [], error);
}
