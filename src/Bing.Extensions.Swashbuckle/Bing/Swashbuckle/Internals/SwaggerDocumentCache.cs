using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Readers;

namespace Bing.Swashbuckle.Internals;

/// <summary>应用独立、按次恢复的快照缓存；限制保留量，不淘汰正在生成的同键请求。</summary>
internal sealed class SwaggerDocumentCache : ISwaggerDocumentCache
{
    private sealed class Entry
    {
        public Lazy<Task<CachedDocument>> Snapshot;
        public DateTimeOffset Expires;
        public bool Completed;
        public long LastAccess;
    }
    private readonly Dictionary<(string Document, string Host, string BasePath, int Version), Entry> _entries = new();
    private readonly object _gate = new();
    private readonly SwaggerCachingOptions _options;
    private readonly Func<DateTimeOffset> _utcNow;
    private int _latestVersion = int.MinValue;
    private long _access;

    public SwaggerDocumentCache() : this(new SwaggerCachingOptions(), () => DateTimeOffset.UtcNow) { }
    public SwaggerDocumentCache(IOptions<SwaggerCachingOptions> options) : this(options.Value, () => DateTimeOffset.UtcNow) { }
    internal SwaggerDocumentCache(SwaggerCachingOptions options, Func<DateTimeOffset> utcNow)
    {
        if (options.Capacity < 1 || options.EntryLifetime <= TimeSpan.Zero)
            throw new ArgumentException("Swagger cache capacity and entry lifetime must be positive.");
        if (!System.Enum.IsDefined(typeof(SwaggerCacheRestorationMode), options.RestorationMode))
            throw new ArgumentOutOfRangeException(nameof(options.RestorationMode));
        _options = options;
        _utcNow = utcNow;
    }

    public async Task<OpenApiDocument> GetAsync(string document, string host, string basePath, int version, Func<Task<string>> generate)
    {
        var key = (Document: document, Host: host, BasePath: basePath, Version: version);
        Entry entry;
        lock (_gate)
        {
            var now = _utcNow();
            if (version > _latestVersion)
            {
                _latestVersion = version;
                foreach (var old in _entries.Keys.Where(item => item.Version < version).ToArray()) _entries.Remove(old);
            }
            if (_entries.TryGetValue(key, out entry) && entry.Completed && entry.Expires <= now)
            { _entries.Remove(key); entry = null; }
            if (entry == null)
            {
                entry = new Entry { Snapshot = new Lazy<Task<CachedDocument>>(async () =>
                    new CachedDocument(await generate().ConfigureAwait(false), _options.RestorationMode), LazyThreadSafetyMode.ExecutionAndPublication) };
                // 旧版本正在处理的请求仍能完成，但不重新占用新版本的缓存。
                if (version == _latestVersion) _entries[key] = entry;
                Trim(now);
            }
            entry.LastAccess = ++_access;
        }
        try
        {
            var snapshot = await entry.Snapshot.Value.ConfigureAwait(false);
            lock (_gate)
            {
                if (!entry.Completed)
                {
                    entry.Completed = true;
                    entry.Expires = _utcNow().Add(_options.EntryLifetime);
                    Trim(_utcNow());
                }
            }
            return snapshot.Restore();
        }
        catch
        {
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry)) _entries.Remove(key);
            }
            throw;
        }
    }

    private void Trim(DateTimeOffset now)
    {
        foreach (var key in _entries.Where(item => item.Value.Completed && item.Value.Expires <= now).Select(item => item.Key).ToArray())
            _entries.Remove(key);
        var completed = _entries.Where(item => item.Value.Completed).ToArray();
        foreach (var item in completed.OrderBy(item => item.Value.LastAccess).Take(Math.Max(0, completed.Length - _options.Capacity)))
            _entries.Remove(item.Key);
    }

    public void Clear() { lock (_gate) _entries.Clear(); }
    public void Invalidate(string documentName)
    {
        if (documentName == null) throw new ArgumentNullException(nameof(documentName));
        lock (_gate)
            foreach (var key in _entries.Keys.Where(item => item.Document == documentName).ToArray()) _entries.Remove(key);
    }
    internal int Count { get { lock (_gate) return _entries.Count; } }

    private sealed class CachedDocument
    {
        private readonly string _json;
        private readonly OpenApiDocument _template;
        public CachedDocument(string json, SwaggerCacheRestorationMode mode)
        {
            _json = json;
            if (mode != SwaggerCacheRestorationMode.ObjectGraph) return;
            var parsed = LosslessOpenApiJson.ReadDocument(json);
            // 先验证整张图能被可靠复制，未知扩展只回退，不保留半成品或共享节点。
            if (OpenApiGraphCloner.TryClone(parsed, out var template)) _template = template;
        }
        public OpenApiDocument Restore() => _template != null && OpenApiGraphCloner.TryClone(_template, out var copy)
            ? copy : LosslessOpenApiJson.ReadDocument(_json);
    }
}
