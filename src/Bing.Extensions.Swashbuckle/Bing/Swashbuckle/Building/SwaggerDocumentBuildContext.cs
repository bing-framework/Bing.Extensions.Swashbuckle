using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Bing.Swashbuckle;

/// <summary>一次文档构建的准备数据；准备完成后冻结，后续写入会失败。</summary>
public sealed class SwaggerDocumentBuildContext
{
    private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);
    private bool _frozen;

    internal SwaggerDocumentBuildContext(string documentName, string host, string basePath)
    { DocumentName = documentName; Host = host; BasePath = basePath; }

    /// <summary>本次构建的文档名。</summary>
    public string DocumentName { get; }
    /// <summary>传给宿主 Provider 的主机名。</summary>
    public string Host { get; }
    /// <summary>传给宿主 Provider 的基础路径。</summary>
    public string BasePath { get; }

    /// <summary>写入不可变文本或 JSON 原文。重复键明确失败，防止多个准备器静默覆盖。</summary>
    public void Add(string key, string value)
    {
        if (_frozen) throw new InvalidOperationException("Swagger document preparation has already been frozen.");
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A preparation key is required.", nameof(key));
        if (value == null) throw new ArgumentNullException(nameof(value));
        _values.Add(key, value);
    }

    internal SwaggerDocumentSnapshot Freeze()
    {
        _frozen = true;
        return new SwaggerDocumentSnapshot(DocumentName, Host, BasePath,
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(_values, StringComparer.Ordinal)));
    }
}

/// <summary>同步过滤器可消费的准备快照，仅包含不可变字符串，不持有 DI 作用域。</summary>
public sealed class SwaggerDocumentSnapshot
{
    internal SwaggerDocumentSnapshot(string documentName, string host, string basePath, IReadOnlyDictionary<string, string> values)
    { DocumentName = documentName; Host = host; BasePath = basePath; Values = values; }

    /// <summary>所属文档名。</summary>
    public string DocumentName { get; }
    /// <summary>所属主机名。</summary>
    public string Host { get; }
    /// <summary>所属基础路径。</summary>
    public string BasePath { get; }
    /// <summary>准备器生成的只读文本；需要对象时由消费者反序列化为自己的副本。</summary>
    public IReadOnlyDictionary<string, string> Values { get; }
}
