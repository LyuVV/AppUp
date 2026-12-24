using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppUp.GitLab;

internal sealed class GitLabUpdateSourceProvider : IUpdateSourceProvider
{
    public string Kind => "GitLab";

    public IUpdateSource Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        GitLabUpdateOptions options = services.GetRequiredService<IOptions<GitLabUpdateOptions>>().Value;
        HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(GitLabUpdateSource.HttpClientName);
        ILogger<GitLabUpdateSource>? logger = services.GetService<ILogger<GitLabUpdateSource>>();
        return new GitLabUpdateSource(options, client, logger);
    }
}
