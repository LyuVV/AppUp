namespace AppUp;

/// <summary>
/// Creates an <see cref="IUpdateSource"/> for a specific <see cref="UpdateSourceOptions.Kind"/>.
/// Implement this interface in a provider package and register it in the service collection.
/// </summary>
public interface IUpdateSourceProvider
{
    /// <summary>The source kind handled by this provider, compared case-insensitively.</summary>
    string Kind { get; }

    /// <summary>Creates the update source using services from the dependency injection container.</summary>
    IUpdateSource Create(IServiceProvider services);
}
