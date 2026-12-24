using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppUp.Gitee;

internal sealed class GiteeUpdateSourceProvider : IUpdateSourceProvider
{
    public string Kind => "Gitee";

    public IUpdateSource Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        GiteeUpdateOptions options = services.GetRequiredService<IOptions<GiteeUpdateOptions>>().Value;
        HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(GiteeUpdateSource.HttpClientName);
        ILogger<GiteeUpdateSource>? logger = services.GetService<ILogger<GiteeUpdateSource>>();
        return new GiteeUpdateSource(options, client, logger);
    }
}
