using System;

namespace Soenneker.Pipedrive.HttpClients;

// Publish the lookup atomically without extending the lifetime of the original credential.
internal sealed record ClientLookup(WeakReference<string> Key, string Id);
