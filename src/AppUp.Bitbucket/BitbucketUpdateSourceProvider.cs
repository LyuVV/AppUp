using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppUp.Bitbucket;

internal sealed class BitbucketUpdateSourceProvider : IUpdateSourceProvider
{
    public string Kind => "Bitbucket";

    public IUpdateSource Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        BitbucketUpdateOptions options = services.GetRequiredService<IOptions<BitbucketUpdateOptions>>().Value;
        HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(BitbucketUpdateSource.HttpClientName);
        ILogger<BitbucketUpdateSource>? logger = services.GetService<ILogger<BitbucketUpdateSource>>();
        return new BitbucketUpdateSource(options, client, logger);
    }
}
