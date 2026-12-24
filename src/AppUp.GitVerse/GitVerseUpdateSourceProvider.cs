using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppUp.GitVerse;

internal sealed class GitVerseUpdateSourceProvider : IUpdateSourceProvider
{
    public string Kind => "GitVerse";

    public IUpdateSource Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        GitVerseUpdateOptions options = services.GetRequiredService<IOptions<GitVerseUpdateOptions>>().Value;
        HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(GitVerseUpdateSource.HttpClientName);
        ILogger<GitVerseUpdateSource>? logger = services.GetService<ILogger<GitVerseUpdateSource>>();
        return new GitVerseUpdateSource(options, client, logger);
    }
}
