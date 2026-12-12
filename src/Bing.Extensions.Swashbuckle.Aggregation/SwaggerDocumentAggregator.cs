using System.Text;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Readers;

namespace Bing.Swashbuckle.Aggregation;

internal sealed class SwaggerDocumentAggregator : ISwaggerDocumentAggregator, IDisposable
{
    private readonly AggregationConfiguration _configuration;
    private readonly HttpClient _client;
    private readonly TimeProvider _clock;
    private readonly IReadOnlyDictionary<string, ServiceState> _services;
    private readonly bool _ownsClient;

    internal SwaggerDocumentAggregator(SwaggerAggregationOptions options, HttpClient client, TimeProvider? timeProvider = null)
        : this(new AggregationConfiguration(options), client, timeProvider)
    {
    }

    internal SwaggerDocumentAggregator(AggregationConfiguration configuration, HttpClient client, TimeProvider? timeProvider = null, bool ownsClient = true)
    {
        _configuration = configuration;
        _client = client;
        _ownsClient = ownsClient;
        _clock = timeProvider ?? TimeProvider.System;
        _services = configuration.Services.ToDictionary(item => item.Key, item => new ServiceState(item.Value), StringComparer.Ordinal);
    }

    public async Task<SwaggerAggregatedDocument> GetDocumentAsync(string serviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (serviceId == null || !_services.TryGetValue(serviceId, out var service))
            throw new SwaggerDocumentAggregationException(serviceId ?? string.Empty, SwaggerAggregationFailure.UnknownService);
        if (ReadCache(service) is { } cached) return cached;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_configuration.Timeout);
        var acquired = false;
        try
        {
            await service.Gate.WaitAsync(deadline.Token).ConfigureAwait(false);
            acquired = true;
            deadline.Token.ThrowIfCancellationRequested();
            if (ReadCache(service) is { } updated) return updated;
            var document = await FetchAsync(serviceId, service.Remote, deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            if (_configuration.CacheDuration > TimeSpan.Zero)
                Volatile.Write(ref service.Cache, new CachedDocument(document, _clock.GetTimestamp()));
            return document;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException error)
        {
            throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.Timeout, innerException: error);
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.Transport, innerException: error);
        }
        finally
        {
            if (acquired) service.Gate.Release();
        }
    }

    private SwaggerAggregatedDocument? ReadCache(ServiceState service)
    {
        var cached = Volatile.Read(ref service.Cache);
        return cached != null && _clock.GetElapsedTime(cached.Timestamp) < _configuration.CacheDuration ? cached.Document : null;
    }

    private async Task<SwaggerAggregatedDocument> FetchAsync(string serviceId, RemoteDocument remote, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, remote.Uri);
        request.Headers.Accept.ParseAdd("application/json, application/yaml, text/yaml");
        foreach (var header in remote.Headers) request.Headers.Add(header.Key, header.Value);
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.UpstreamStatus, (int)response.StatusCode);
        if (response.Content.Headers.ContentLength > _configuration.MaxResponseBytes)
            throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.ResponseTooLarge);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var content = new MemoryStream(Math.Min(_configuration.MaxResponseBytes, 64 * 1024));
        var buffer = new byte[8192];
        while (true)
        {
            var capacity = (int)Math.Min(buffer.Length, (long)_configuration.MaxResponseBytes - content.Length + 1);
            var read = await stream.ReadAsync(buffer.AsMemory(0, capacity), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (content.Length + read > _configuration.MaxResponseBytes)
                throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.ResponseTooLarge);
            content.Write(buffer, 0, read);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var result = Validate(serviceId, content.ToArray(), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    internal static SwaggerAggregatedDocument Validate(string serviceId, byte[] content, CancellationToken cancellationToken)
    {
        try
        {
            var text = new UTF8Encoding(false, true).GetString(content).TrimStart('\uFEFF');
            DocumentStructureGuard.Validate(text, cancellationToken);
            var document = new OpenApiStringReader(new OpenApiReaderSettings
            {
                LoadExternalRefs = false,
                ReferenceResolution = ReferenceResolutionSetting.ResolveLocalReferences,
                MaxDepth = DocumentStructureGuard.MaximumDepth,
                MaxNodeCount = DocumentStructureGuard.MaximumNodes
            }).Read(text, out var diagnostic);
            if (document == null || diagnostic.Errors.Count != 0 ||
                (diagnostic.SpecificationVersion != OpenApiSpecVersion.OpenApi2_0 && diagnostic.SpecificationVersion != OpenApiSpecVersion.OpenApi3_0))
                throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.InvalidDocument);
            var json = text.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal);
            return new SwaggerAggregatedDocument(content, json ? "application/json; charset=utf-8" : "application/yaml; charset=utf-8",
                diagnostic.SpecificationVersion == OpenApiSpecVersion.OpenApi2_0 ? "2.0" : "3.0");
        }
        catch (SwaggerDocumentAggregationException)
        {
            throw;
        }
        catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException)
        {
            throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.InvalidDocument, innerException: error);
        }
    }

    public void Dispose() { if (_ownsClient) _client.Dispose(); }

    private sealed class ServiceState(RemoteDocument remote)
    {
        internal RemoteDocument Remote { get; } = remote;
        internal SemaphoreSlim Gate { get; } = new(1, 1);
        internal CachedDocument? Cache;
    }

    private sealed record CachedDocument(SwaggerAggregatedDocument Document, long Timestamp);
}
