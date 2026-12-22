using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Utils.HttpClientCache;

namespace Soenneker.Pipedrive.HttpClients.Tests;

public sealed class ClientOwnershipTests
{
    [Test]
    public async Task EqualKeyCopiesReuseTheOriginalClient(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        await using var provider = new PipedriveOpenApiHttpClient(cache, config);
        const string key = "first";
        var first = await provider.Get(key, cancellationToken);
        var other = await provider.Get("second", cancellationToken);
        var copy = await provider.Get(new string(key.AsSpan()), cancellationToken);
        if (ReferenceEquals(first, other) || !ReferenceEquals(first, copy))
            throw new InvalidOperationException("Client selection must follow the key value.");
    }

    [Test]
    public async Task ConcurrentFirstCallsShareOneClient(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Pipedrive:ApiKey"] = "sample";
        await using var provider = new PipedriveOpenApiHttpClient(cache, config);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<System.Net.Http.HttpClient> GetClient()
        {
            await start.Task;
            return await provider.Get(cancellationToken);
        }

        var calls = new Task<System.Net.Http.HttpClient>[16];
        for (int i = 0; i < calls.Length; i++)
            calls[i] = GetClient();

        start.SetResult();
        var clients = await Task.WhenAll(calls);
        foreach (var client in clients)
        {
            if (!ReferenceEquals(clients[0], client))
                throw new InvalidOperationException("Concurrent callers received different clients.");
        }
    }

    [Test]
    public async Task DisposingOneProviderPreservesAnotherProvidersClient(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Pipedrive:ApiKey"] = "sample";
        await using var surviving = new PipedriveOpenApiHttpClient(cache, config);
        var client = await surviving.Get(cancellationToken);
        using (var other = new PipedriveOpenApiHttpClient(cache, config))
            _ = await other.Get(cancellationToken);

        if (!ReferenceEquals(client, await surviving.Get(cancellationToken)))
            throw new InvalidOperationException("Disposing another provider evicted this client's cache entry.");
        client.CancelPendingRequests();
    }
}
