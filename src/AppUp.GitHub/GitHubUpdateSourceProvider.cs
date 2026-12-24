using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppUp.GitHub;

internal sealed class GitHubUpdateSourceProvider : IUpdateSourceProvider
{
    public string Kind => "GitHub";

    public IUpdateSource Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        GitHubUpdateOptions options = services.GetRequiredService<IOptions<GitHubUpdateOptions>>().Value;
        HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(GitHubUpdateSource.HttpClientName);
        ILogger<GitHubUpdateSource>? logger = services.GetService<ILogger<GitHubUpdateSource>>();
        return new GitHubUpdateSource(options, client, logger);
    }
}
