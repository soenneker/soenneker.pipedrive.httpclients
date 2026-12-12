using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Soenneker.Pipedrive.HttpClients.Abstract;
using Soenneker.Pipedrive.HttpClients.Registrars;

namespace Soenneker.Pipedrive.HttpClients.Tests;

public sealed class ClientLookupTests
{
    [Test]
    public async Task KeyChangesSelectTheCorrectClient(CancellationToken cancellationToken)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Pipedrive:ApiKey"] = "first";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddPipedriveOpenApiHttpClientAsScoped();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var transport = scope.ServiceProvider.GetRequiredService<IPipedriveOpenApiHttpClient>();
        var first = await transport.Get(cancellationToken);
        if (!ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("An unchanged key lost its cached client.");

        config["Pipedrive:ApiKey"] = "second";
        if (ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("A changed key reused the previous client.");

        config["Pipedrive:ApiKey"] = "first";
        if (!ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("Restoring a key did not select its original client.");
    }
}
