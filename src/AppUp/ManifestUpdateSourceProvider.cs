using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppUp;

internal sealed class ManifestUpdateSourceProvider : IUpdateSourceProvider
{
    internal const string HttpClientName = "AppUp.Manifest";

    public string Kind => "Manifest";

    public IUpdateSource Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        UpdaterOptions options = services.GetRequiredService<IOptions<UpdaterOptions>>().Value;
        HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName);
        ILogger<ManifestUpdateSource>? logger = services.GetService<ILogger<ManifestUpdateSource>>();
        return new ManifestUpdateSource(options.Source, client, logger);
    }
}
