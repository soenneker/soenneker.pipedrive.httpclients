using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Utils.HttpClientCache;

namespace Soenneker.Pipedrive.HttpClients.Tests;

public sealed class ClientConfigurationTests
{
    [Test]
    public async Task CachedClientAndNewProviderUseIndependentSettings(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Pipedrive:ApiKey"] = "sample";

        await using var first = new PipedriveOpenApiHttpClient(cache, config);
        var original = await first.Get(cancellationToken);
        if (original.BaseAddress != new Uri("https://api.pipedrive.com/api/v2/"))
            throw new InvalidOperationException("Unexpected initial endpoint.");
        if (original.DefaultRequestHeaders.GetValues("Authorization").Single() != "Bearer sample")
            throw new InvalidOperationException("Unexpected default header.");

        config["Pipedrive:ClientBaseUrl"] = "https://override.invalid/api/";
        config["Pipedrive:AuthHeaderName"] = "X-Example";
        config["Pipedrive:AuthHeaderValueTemplate"] = "key-{token}-{token}";
        if (!ReferenceEquals(original, await first.Get(cancellationToken)))
            throw new InvalidOperationException("The cached client changed.");

        await using var second = new PipedriveOpenApiHttpClient(cache, config);
        var client = await second.Get(cancellationToken);
        if (ReferenceEquals(original, client) || client.BaseAddress != new Uri("https://override.invalid/api/"))
            throw new InvalidOperationException("New provider did not use the configured endpoint.");
        if (client.DefaultRequestHeaders.GetValues("X-Example").Single() != "key-sample-sample")
            throw new InvalidOperationException("Custom token substitution failed.");
        var other = await second.Get("other", cancellationToken);
        if (ReferenceEquals(client, other) || other.DefaultRequestHeaders.GetValues("X-Example").Single() != "key-other-other")
            throw new InvalidOperationException("Credentials shared a client.");
    }
}
