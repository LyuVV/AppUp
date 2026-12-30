using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppUp.OwnHub;

internal sealed class OwnHubUpdateSourceProvider : IUpdateSourceProvider
{
    public string Kind => "OwnHub";

    public IUpdateSource Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        OwnHubUpdateOptions options = services.GetRequiredService<IOptions<OwnHubUpdateOptions>>().Value;
        HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(OwnHubUpdateSource.HttpClientName);
        ILogger<OwnHubUpdateSource>? logger = services.GetService<ILogger<OwnHubUpdateSource>>();
        return new OwnHubUpdateSource(options, client, logger);
    }
}
