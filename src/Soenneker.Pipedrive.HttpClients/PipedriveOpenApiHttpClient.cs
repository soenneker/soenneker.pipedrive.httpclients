using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Hashing.XxHash;
using Soenneker.Pipedrive.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Pipedrive.HttpClients;

/// <inheritdoc cref="IPipedriveOpenApiHttpClient" />
public sealed class PipedriveOpenApiHttpClient : IPipedriveOpenApiHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _configuration;
    private readonly Uri _baseUrl;
    private readonly string _authHeaderName;
    private const string _defaultTemplate = "Bearer {token}";
    private readonly string? _authHeaderValueTemplate;
    private volatile WeakReference<string>? _firstApiKey;
    private volatile ConditionalWeakTable<string, string>? _lookups;
    private readonly Lock _clientIdsLock = new();
    private string? _firstClientId;
    private HashSet<string>? _otherClientIds;
    private string? _instanceId;

    private static readonly Uri _prodBaseAddress = new("https://api.pipedrive.com/api/v2/");

    public PipedriveOpenApiHttpClient(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _configuration = config;
        _baseUrl = config["Pipedrive:ClientBaseUrl"] is { } url ? new Uri(url) : _prodBaseAddress;
        _authHeaderName = config["Pipedrive:AuthHeaderName"] ?? "Authorization";
        _authHeaderValueTemplate = config["Pipedrive:AuthHeaderValueTemplate"];
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return Get(_configuration.GetStringStrict("Pipedrive:ApiKey"), cancellationToken);
    }

    public ValueTask<HttpClient> Get(string apiKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        string clientId = ResolveClientId(apiKey);

        return _httpClientCache.Get(clientId,
            (apiKey, provider: this), static state =>
            {
                string authHeaderValue = state.provider._authHeaderValueTemplate is null
                    ? "Bearer " + state.apiKey
                    : state.provider._authHeaderValueTemplate.Replace("{token}", state.apiKey, StringComparison.Ordinal);

                return new HttpClientOptions
                {
                    BaseAddress = state.provider._baseUrl,
                    DefaultRequestHeaders = new Dictionary<string, string>
                    {
                        {state.provider._authHeaderName, authHeaderValue},
                    }
                };
            }, cancellationToken);
    }

    private string GetClientId(string apiKey)
    {
        string value = $"{apiKey}\0{_baseUrl}\0{_authHeaderName}\0{_authHeaderValueTemplate ?? _defaultTemplate}";

        return $"{_instanceId}:{XxHash3Util.Hash(value)}";
    }

    private string ResolveClientId(string apiKey)
    {
        if (_firstApiKey is { } first && first.TryGetTarget(out string? key) && ReferenceEquals(key, apiKey))
            return _firstClientId!;

        if (_lookups is { } lookups && lookups.TryGetValue(apiKey, out string? id))
            return id;

        return AddClientId(apiKey);
    }

    private string AddClientId(string apiKey)
    {
        lock (_clientIdsLock)
        {
            // Publish the ID before the weak key. Single-key providers need no lookup table.
            if (_firstApiKey is null)
            {
                _instanceId ??= CreateCacheKey();
                _firstClientId = GetClientId(apiKey);
                _firstApiKey = new WeakReference<string>(apiKey);
                return _firstClientId;
            }

            if (_firstApiKey.TryGetTarget(out string? first) && first == apiKey)
                return _firstClientId!;

            if (_lookups is { } lookups && lookups.TryGetValue(apiKey, out string? existing))
                return existing;

            string id = GetClientId(apiKey);
            if (id == _firstClientId)
            {
                _firstApiKey.SetTarget(apiKey);
                return _firstClientId;
            }

            (_otherClientIds ??= new HashSet<string>(StringComparer.Ordinal)).Add(id);
            (_lookups ??= new ConditionalWeakTable<string, string>()).Add(apiKey, id);
            return id;
        }
    }

    private (string? First, string[] Others) SnapshotClientIds()
    {
        // Never hold the lock while calling the cache or awaiting cleanup.
        lock (_clientIdsLock)
            return (_firstClientId, _otherClientIds is null ? [] : [.. _otherClientIds]);
    }

    private static string CreateCacheKey()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);
        return System.Buffers.Text.Base64Url.EncodeToString(bytes);
    }

    public void Dispose()
    {
        (string? first, string[] others) = SnapshotClientIds();
        if (first is not null)
            _httpClientCache.RemoveSync(first);

        foreach (string clientId in others)
            _httpClientCache.RemoveSync(clientId);
    }

    public async ValueTask DisposeAsync()
    {
        (string? first, string[] others) = SnapshotClientIds();
        if (first is not null)
            await _httpClientCache.Remove(first);

        foreach (string clientId in others)
            await _httpClientCache.Remove(clientId);
    }
}
