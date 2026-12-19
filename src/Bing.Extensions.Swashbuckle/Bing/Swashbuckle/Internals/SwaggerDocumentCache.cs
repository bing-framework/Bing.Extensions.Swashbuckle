using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Readers;

namespace Bing.Swashbuckle.Internals;

/// <summary>应用独立、按次恢复的快照缓存；限制保留量，不淘汰正在生成的同键请求。</summary>
internal sealed partial class SwaggerDocumentCache : ISwaggerDocumentCache
{
    private sealed class Entry
    {
        public Lazy<Task<CachedDocument>> Snapshot;
        public DateTimeOffset Expires;
        public bool Completed;
        public long LastAccess;
        public int JsonBytes;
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
#if NET6_0_OR_GREATER
        if (options.EnableMetrics)
            _metrics = new CacheMetrics(this);
#endif
    }

    public async Task<OpenApiDocument> GetAsync(string document, string host, string basePath, int version, Func<Task<string>> generate)
    {
        var key = (Document: document, Host: host, BasePath: basePath, Version: version);
        Entry entry;
        string result;
        lock (_gate)
        {
            var now = _utcNow();
            AdvanceVersion(version);
            if (_entries.TryGetValue(key, out entry) && entry.Completed && entry.Expires <= now)
            { _entries.Remove(key); entry = null; }
            result = entry == null ? "miss" : entry.Completed ? "hit" : "wait";
            if (entry == null)
            {
                entry = new Entry { Snapshot = new Lazy<Task<CachedDocument>>(() => GenerateAsync(generate),
                    LazyThreadSafetyMode.ExecutionAndPublication) };
                // 旧版本正在处理的请求仍能完成，但不重新占用新版本的缓存。
                if (version == _latestVersion) _entries[key] = entry;
                Trim(now);
            }
            entry.LastAccess = ++_access;
        }
#if NET6_0_OR_GREATER
        _metrics?.Request(result);
#endif
        try
        {
            var snapshot = await entry.Snapshot.Value.ConfigureAwait(false);
            lock (_gate)
            {
                if (!entry.Completed)
                {
                    entry.Completed = true;
                    entry.JsonBytes = snapshot.JsonBytes;
                    entry.Expires = _utcNow().Add(_options.EntryLifetime);
                    Trim(_utcNow());
                }
            }
            return Restore(snapshot);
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

    private void AdvanceVersion(int version)
    {
        if (version <= _latestVersion) return;
        _latestVersion = version;
        foreach (var old in _entries.Keys.Where(item => item.Version < version).ToArray()) _entries.Remove(old);
#if NET6_0_OR_GREATER
        _refreshes.Clear();
#endif
    }

    private async Task<CachedDocument> GenerateAsync(Func<Task<string>> generate)
    {
#if NET6_0_OR_GREATER
        if (_metrics != null)
        {
            var start = Stopwatch.GetTimestamp();
            try
            {
                var json = await generate().ConfigureAwait(false);
                return new CachedDocument(json, _options.RestorationMode, System.Text.Encoding.UTF8.GetByteCount(json));
            }
            finally { _metrics.Build(start); }
        }
#endif
        return new CachedDocument(await generate().ConfigureAwait(false), _options.RestorationMode);
    }

    private OpenApiDocument Restore(CachedDocument snapshot)
    {
#if NET6_0_OR_GREATER
        if (_metrics != null)
        {
            var start = Stopwatch.GetTimestamp();
            var copied = false;
            try { return snapshot.Restore(out copied); }
            finally { _metrics.Restore(start, !copied && _options.RestorationMode == SwaggerCacheRestorationMode.ObjectGraph); }
        }
#endif
        return snapshot.Restore(out _);
    }

    private void Trim(DateTimeOffset now)
    {
        foreach (var key in _entries.Where(item => item.Value.Completed && item.Value.Expires <= now).Select(item => item.Key).ToArray())
            _entries.Remove(key);
        var completed = _entries.Where(item => item.Value.Completed).ToArray();
        foreach (var item in completed.OrderBy(item => item.Value.LastAccess).Take(Math.Max(0, completed.Length - _options.Capacity)))
            _entries.Remove(item.Key);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
#if NET6_0_OR_GREATER
            _refreshes.Clear();
#endif
        }
    }
    public void Invalidate(string documentName)
    {
        if (documentName == null) throw new ArgumentNullException(nameof(documentName));
        lock (_gate)
        {
            foreach (var key in _entries.Keys.Where(item => item.Document == documentName).ToArray()) _entries.Remove(key);
#if NET6_0_OR_GREATER
            foreach (var key in _refreshes.Keys.Where(item => item.Document == documentName).ToArray()) _refreshes.Remove(key);
#endif
        }
    }
    internal int Count { get { lock (_gate) return _entries.Count; } }

    private sealed class CachedDocument
    {
        private readonly string _json;
        private readonly OpenApiDocument _template;
        public int JsonBytes { get; }
        public CachedDocument(string json, SwaggerCacheRestorationMode mode, int jsonBytes = 0)
        {
            _json = json;
            JsonBytes = jsonBytes;
            if (mode != SwaggerCacheRestorationMode.ObjectGraph) return;
            var parsed = LosslessOpenApiJson.ReadDocument(json);
            // 先验证整张图能被可靠复制，未知扩展只回退，不保留半成品或共享节点。
            if (OpenApiGraphCloner.TryClone(parsed, out var template)) _template = template;
        }
        public OpenApiDocument Restore(out bool copied)
        {
            if (_template != null && OpenApiGraphCloner.TryClone(_template, out var copy))
            {
                copied = true;
                return copy;
            }
            copied = false;
            return LosslessOpenApiJson.ReadDocument(_json);
        }
    }
}
