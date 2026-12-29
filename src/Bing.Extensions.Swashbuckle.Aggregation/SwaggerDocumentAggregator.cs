using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
        var content = await ReadBoundedAsync(response.Content, _configuration.MaxResponseBytes, cancellationToken).ConfigureAwait(false)
            ?? throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.ResponseTooLarge);
        var result = Validate(serviceId, content, cancellationToken, _configuration.MaxResponseBytes);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>读取至上限后额外探测一个字节，超限返回空引用，取消则中止读取。</summary>
    internal static async Task<byte[]?> ReadBoundedAsync(HttpContent source, int maxBytes, CancellationToken cancellationToken)
    {
        if (source.Headers.ContentLength > maxBytes) return null;

        await using var stream = await source.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var content = new MemoryStream(Math.Min(maxBytes, 64 * 1024));
        var buffer = new byte[8192];
        while (true)
        {
            var capacity = (int)Math.Min(buffer.Length, (long)maxBytes - content.Length + 1);
            var read = await stream.ReadAsync(buffer.AsMemory(0, capacity), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (content.Length + read > maxBytes) return null;
            content.Write(buffer, 0, read);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return content.ToArray();
    }

    internal static SwaggerAggregatedDocument Validate(string serviceId, byte[] content, CancellationToken cancellationToken, int maxBytes = 4 * 1024 * 1024)
    {
        try
        {
            var text = new UTF8Encoding(false, true).GetString(content).TrimStart('\uFEFF');
            var version = DocumentStructureGuard.Validate(text, cancellationToken);
            // 流式 YAML 也能以左花括号开头，必须按实际语法选择响应类型。
            JsonObject? json = null;
            if (text.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal))
            {
                try { json = OpenApiStructure.ParseJson(text); }
                catch (JsonException) { /* 交给 YAML 读取器判断流式映射。 */ }
            }
            var media = json == null ? "application/yaml; charset=utf-8" : "application/json; charset=utf-8";
            if (OpenApiStructure.IsVersion(version, "3.1"))
            {
                OpenApi31Document.Validate(json ?? OpenApiYaml.Read(text, maxBytes, cancellationToken), cancellationToken);
                return new SwaggerAggregatedDocument(content, media, "3.1");
            }
            if (version == null && text.Contains("schemes", StringComparison.Ordinal))
                text = Swagger2Conversion.ReaderInput(json ?? OpenApiYaml.Read(text, maxBytes, cancellationToken), text);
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
            return new SwaggerAggregatedDocument(content, media,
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
