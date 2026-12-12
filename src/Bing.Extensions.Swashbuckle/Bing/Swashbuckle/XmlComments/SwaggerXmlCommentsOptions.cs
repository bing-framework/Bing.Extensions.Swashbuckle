using System;
using System.Collections.Generic;
using System.Reflection;

namespace Bing.Swashbuckle;

/// <summary>配置参与 Swagger XML 注释聚合的程序集和文件。</summary>
public sealed class SwaggerXmlCommentsOptions
{
    /// <summary>用于查找相邻 XML 文件和解析隐式 inheritdoc 的程序集。</summary>
    public IList<Assembly> Assemblies { get; } = new List<Assembly>();

    /// <summary>显式 XML 文件路径；显式文件优先于程序集相邻文件。</summary>
    public IList<string> XmlPaths { get; } = new List<string>();

    /// <summary>是否将 Controller 摘要用作标签说明。</summary>
    public bool IncludeControllerComments { get; set; }

    /// <summary>是否解析成员级及受支持注释节中的 inheritdoc。</summary>
    public bool ResolveInheritdoc { get; set; } = true;

    /// <summary>是否允许可信 XML 使用 XPath 1.0 节点选择器和深层继承。默认只允许受限语法。</summary>
    public bool UseXPathSelectors { get; set; }

    /// <summary>是否按完整 XML 名称匹配注释节，并只将无命名空间的标准标签解释为继承指令和参数引用。</summary>
    public bool StrictNamespaceMatching { get; set; }

    /// <summary>是否跳过不存在的 XML 文件。</summary>
    public bool IgnoreMissingFiles { get; set; }

    internal SwaggerXmlCommentsOptionsSnapshot Snapshot()
    {
        var assemblies = new List<Assembly>();
        foreach (var assembly in Assemblies)
        {
            if (assembly == null)
                throw new ArgumentException("Swagger XML comment assemblies cannot contain null values.", nameof(Assemblies));
            assemblies.Add(assembly);
        }

        var xmlPaths = new List<string>();
        foreach (var xmlPath in XmlPaths)
        {
            if (string.IsNullOrWhiteSpace(xmlPath))
                throw new ArgumentException("Swagger XML comment paths cannot be empty.", nameof(XmlPaths));
            xmlPaths.Add(System.IO.Path.GetFullPath(xmlPath));
        }

        if (assemblies.Count == 0 && xmlPaths.Count == 0)
            throw new ArgumentException("At least one assembly or XML path must be specified.");

        return new SwaggerXmlCommentsOptionsSnapshot(
            assemblies.ToArray(),
            xmlPaths.ToArray(),
            IncludeControllerComments,
            ResolveInheritdoc,
            IgnoreMissingFiles,
            UseXPathSelectors,
            StrictNamespaceMatching);
    }
}

internal sealed class SwaggerXmlCommentsOptionsSnapshot
{
    public SwaggerXmlCommentsOptionsSnapshot(
        Assembly[] assemblies,
        string[] xmlPaths,
        bool includeControllerComments,
        bool resolveInheritdoc,
        bool ignoreMissingFiles,
        bool useXPathSelectors,
        bool strictNamespaceMatching)
    {
        Assemblies = assemblies;
        XmlPaths = xmlPaths;
        IncludeControllerComments = includeControllerComments;
        ResolveInheritdoc = resolveInheritdoc;
        IgnoreMissingFiles = ignoreMissingFiles;
        UseXPathSelectors = useXPathSelectors;
        StrictNamespaceMatching = strictNamespaceMatching;
    }

    public Assembly[] Assemblies { get; }
    public string[] XmlPaths { get; }
    public bool IncludeControllerComments { get; }
    public bool ResolveInheritdoc { get; }
    public bool IgnoreMissingFiles { get; }
    public bool UseXPathSelectors { get; }
    public bool StrictNamespaceMatching { get; }
}
