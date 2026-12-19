#if NET6_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bing.Swashbuckle.Internal;

namespace Bing.Swashbuckle.Internals;

internal sealed partial class SwaggerDocumentCache : IDisposable
{
    private readonly Dictionary<(string Document, string Host, string BasePath, int Version), object> _refreshes = new();
    private readonly CacheMetrics _metrics;
    private readonly InvalidationWindow<(string Document, string Host, string BasePath)> _invalidations = new();

    internal bool ApplyInvalidation(SwaggerCacheInvalidation message)
    {
        var target = (message.DocumentName, message.Host, message.BasePath);
        lock (_gate)
        {
            if (!_invalidations.TryAdvance(target, message.Version, _options.Capacity)) return false;
            // AdvanceVersion 只保留当前 ApiExplorer 版本的快照和刷新凭据。
            var key = (message.DocumentName, message.Host, message.BasePath, _latestVersion);
            _entries.Remove(key);
            _refreshes.Remove(key);
            return true;
        }
    }

    // 保留原快照直到新文档已生成并可恢复。失效、版本变化和后续刷新都会撤销本次发布资格。
    internal async Task<bool> RefreshAsync(string document, string host, string basePath, int version,
        Func<Task<string>> generate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = (document, host, basePath, version);
        var ticket = new object();
        lock (_gate)
        {
            if (version < _latestVersion) return false;
            AdvanceVersion(version);
            _refreshes[key] = ticket;
        }
        try
        {
            var snapshot = await GenerateAsync(generate).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Restore(snapshot);
            var completed = Task.FromResult(snapshot);
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_refreshes.TryGetValue(key, out var current) || current != ticket) return false;
                var now = _utcNow();
                _entries[key] = new Entry
                {
                    Snapshot = new Lazy<Task<CachedDocument>>(() => completed),
                    Completed = true, LastAccess = ++_access,
                    JsonBytes = snapshot.JsonBytes, Expires = now.Add(_options.EntryLifetime)
                };
                Trim(now);
                return true;
            }
        }
        finally
        {
            lock (_gate)
                if (_refreshes.TryGetValue(key, out var current) && current == ticket)
                    _refreshes.Remove(key);
        }
    }

    public void Dispose() => _metrics?.Dispose();

    private sealed class CacheMetrics : IDisposable
    {
        private readonly Meter _meter = new("Bing.Swashbuckle.Cache");
        private readonly Counter<long> _requests;
        private readonly Counter<long> _fallbacks;
        private readonly Histogram<double> _build;
        private readonly Histogram<double> _restore;

        internal CacheMetrics(SwaggerDocumentCache cache)
        {
            _requests = _meter.CreateCounter<long>("swagger.cache.requests");
            _fallbacks = _meter.CreateCounter<long>("swagger.cache.graph.fallbacks");
            _build = _meter.CreateHistogram<double>("swagger.cache.build.duration", "ms");
            _restore = _meter.CreateHistogram<double>("swagger.cache.restore.duration", "ms");
            _meter.CreateObservableGauge("swagger.cache.entries", () =>
            {
                lock (cache._gate) return cache._entries.Values.LongCount(entry => entry.Completed);
            });
            _meter.CreateObservableGauge("swagger.cache.json.bytes", () =>
            {
                lock (cache._gate) return cache._entries.Values.Sum(entry => (long)entry.JsonBytes);
            }, "By");
        }

        internal void Request(string result) => _requests.Add(1, new KeyValuePair<string, object>("result", result));
        internal void Build(long start) => _build.Record(Elapsed(start));
        internal void Restore(long start, bool fallback)
        {
            _restore.Record(Elapsed(start));
            if (fallback) _fallbacks.Add(1);
        }
        private static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
        public void Dispose() => _meter.Dispose();
    }
}
#endif
