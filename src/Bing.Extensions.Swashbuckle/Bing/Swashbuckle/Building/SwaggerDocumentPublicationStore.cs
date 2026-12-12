using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Bing.Swashbuckle.Internals;
using Microsoft.OpenApi.Models;

namespace Bing.Swashbuckle;

/// <summary>后台预生成文档的有界内存发布存储。只发布完整不可变 JSON，调度、授权和健康检查由宿主管理。</summary>
public sealed class SwaggerDocumentPublicationStore
{
    private readonly object _gate = new object();
    private readonly Dictionary<string, SwaggerPublishedDocument> _documents = new Dictionary<string, SwaggerPublishedDocument>(StringComparer.Ordinal);
    private readonly Dictionary<string, RefreshState> _refreshes = new Dictionary<string, RefreshState>(StringComparer.Ordinal);
    private readonly int _capacity;
    private readonly int _maximumDocumentBytes;
    private long _revision;

    /// <summary>显式选择文档数上限和单份 UTF-8 JSON 字节上限；超大文档拒绝发布，容量满时淘汰最早发布的条目。</summary>
    public SwaggerDocumentPublicationStore(int capacity, int maximumDocumentBytes)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (maximumDocumentBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumDocumentBytes));
        _capacity = capacity;
        _maximumDocumentBytes = maximumDocumentBytes;
    }

    /// <summary>当前保留条目数，包含已过期但可供宿主显式选择的旧快照。</summary>
    public int Count { get { lock (_gate) return _documents.Count; } }

    /// <summary>读取新鲜的完整快照；从未发布或已经过期均返回 false。</summary>
    public bool TryGet(string documentName, out SwaggerPublishedDocument document) => TryGet(documentName, false, out document);

    /// <summary>显式选择是否读取过期旧值；刷新失败不覆盖旧值，由宿主决定是否继续服务过期内容。</summary>
    public bool TryGet(string documentName, bool allowExpired, out SwaggerPublishedDocument document)
    {
        if (documentName == null) throw new ArgumentNullException(nameof(documentName));
        lock (_gate)
        {
            if (_documents.TryGetValue(documentName, out var current) && (allowExpired || current.ExpiresAt > DateTimeOffset.UtcNow))
            { document = current; return true; }
            document = null;
            return false;
        }
    }

    /// <summary>撤销当前所有已发布文档，并使此前启动但尚未完成的刷新失效。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _documents.Clear();
            _minimumRevision = Interlocked.Increment(ref _revision);
        }
    }

    private long _minimumRevision;
    internal long ReserveRevision(string name)
    {
        lock (_gate)
        {
            if (!_refreshes.TryGetValue(name, out var state))
                _refreshes.Add(name, state = new RefreshState());
            state.Active++;
            return Interlocked.Increment(ref _revision);
        }
    }

    internal void CompleteRefresh(string name)
    {
        lock (_gate)
        {
            if (--_refreshes[name].Active == 0) _refreshes.Remove(name);
        }
    }

    internal bool Publish(string name, string json, long revision, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        if (Encoding.UTF8.GetByteCount(json) > _maximumDocumentBytes)
            throw new InvalidOperationException("The generated Swagger document exceeds the publication byte limit.");
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // 已发布值即使被容量淘汰，也不能让尚未结束的旧刷新将它重新发布。
            if (revision <= _minimumRevision || _refreshes[name].LastPublished > revision ||
                _documents.TryGetValue(name, out var previous) && previous.Revision > revision)
                return false;
            var now = DateTimeOffset.UtcNow;
            var document = new SwaggerPublishedDocument(name, json, revision, now, now.Add(lifetime));
            if (!_documents.ContainsKey(name) && _documents.Count == _capacity)
                _documents.Remove(_documents.OrderBy(pair => pair.Value.Revision).First().Key);
            _documents[name] = document;
            _refreshes[name].LastPublished = revision;
            return true;
        }
    }

    private sealed class RefreshState
    {
        public int Active;
        public long LastPublished;
    }
}

/// <summary>一次成功发布的版本；JSON 是不可变文本，读取对象时始终返回独立副本。</summary>
public sealed class SwaggerPublishedDocument
{
    internal SwaggerPublishedDocument(string name, string json, long revision, DateTimeOffset publishedAt, DateTimeOffset expiresAt)
    { DocumentName = name; Json = json; Revision = revision; PublishedAt = publishedAt; ExpiresAt = expiresAt; }

    /// <summary>文档名。</summary>
    public string DocumentName { get; }
    /// <summary>保留精确数值的 OpenAPI 3 JSON，可直接作为只读 HTTP 响应。</summary>
    public string Json { get; }
    /// <summary>本存储内单调递增的构建序号；较旧构建不能覆盖已成功发布的新构建。</summary>
    public long Revision { get; }
    /// <summary>发布完成时间。</summary>
    public DateTimeOffset PublishedAt { get; }
    /// <summary>绝对过期时间，读取不续期。</summary>
    public DateTimeOffset ExpiresAt { get; }
    /// <summary>恢复可修改的独立 OpenAPI 对象，不会改变已发布内容。</summary>
    public OpenApiDocument ReadDocument() => LosslessOpenApiJson.ReadDocument(Json);
}
