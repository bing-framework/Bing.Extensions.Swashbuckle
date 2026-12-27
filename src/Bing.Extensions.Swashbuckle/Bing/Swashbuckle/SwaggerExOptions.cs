using System;
using System.Collections.Generic;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Bing.Swashbuckle;

/// <summary>
/// Swagger 扩展选项配置
/// </summary>
public class SwaggerExOptions
{
    /// <summary>
    /// 初始化一个<see cref="SwaggerExOptions"/>类型的实例
    /// </summary>
    public SwaggerExOptions() { }

    // 适配包只挂载自己的页面，共用一次核心管线及最终文档列表。
    internal Action<IApplicationBuilder> ScalarUI { get; set; }
    internal Action<IApplicationBuilder> Knife4jUI { get; set; }

    /// <summary>优先展示的文档分组名称。未匹配时保留原顺序。</summary>
    public string DefaultDocumentName { get; set; }

    internal List<(string Name, string Path)> AggregatedDocuments { get; } = new();

    /// <summary>向三个 UI 追加宿主已映射的聚合或合并文档。路径从应用根目录计算，省略 PathBase。</summary>
    public void AddAggregatedDocument(string name, string path)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A document name is required.", nameof(name));
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("/", StringComparison.Ordinal) ||
            path.StartsWith("//", StringComparison.Ordinal) || path.IndexOfAny(new[] { '\\', '?', '#', '%' }) >= 0 ||
            Array.Exists(path.Split('/'), part => part == "." || part == ".."))
            throw new ArgumentException("Expected an application-local document path without PathBase.", nameof(path));
        AggregatedDocuments.Add((name, path));
    }

    /// <summary>
    /// 项目名称
    /// </summary>
    public string ProjectName { get; set; } = "My Api";

    /// <summary>
    /// 路由前缀。默认：swagger
    /// </summary>
    public string RoutePrefix { get; set; } = "swagger";

    /// <summary>
    /// Api版本列表
    /// </summary>
    public List<ApiVersion> ApiVersions { get; set; } = new List<ApiVersion>();

    /// <summary>
    /// 是否启用自定义首页
    /// </summary>
    public bool EnableCustomIndex { get; set; }

    /// <summary>
    /// 是否启用缓存
    /// </summary>
    public bool EnableCached { get; set; }

    /// <summary>
    /// 是否启用API版本号
    /// </summary>
    public bool EnableApiVersion { get; set; }

    /// <summary>按 ApiExplorer 版本号指定替代版本，例如将 1.0 映射到 v2。仅启用版本管理时生效。</summary>
    public Dictionary<string, string> ApiVersionSuccessors { get; } = new Dictionary<string, string>();

    /// <summary>
    /// Api分组类型
    /// </summary>
    public Type ApiGroupType { get; set; }

    /// <summary>
    /// 枚举前缀
    /// </summary>
    public string EnumPrefix { get; set; } = "<p>枚举值：</p>";

    /// <summary>
    /// 枚举项格式化
    /// </summary>
    /// <remarks>
    /// 0 : 值, 1 : 名称, 2 : 描述
    /// </remarks>
    public string EnumItemFormat { get; set; } = "<b>{0} - {1}</b>: {2}";

    /// <summary>
    /// Swagger授权登录账号，未指定则不启用
    /// </summary>
    public List<SwaggerAuthorizationUser> SwaggerAuthorizations { get; set; } = new List<SwaggerAuthorizationUser>();

    /// <summary>文档登录的会话及 Cookie 设置。</summary>
    public SwaggerAuthorizationOptions Authorization { get; set; } = new SwaggerAuthorizationOptions();

    /// <summary>可选的文档页面 CSP。设为非 null 时启用受控首页及注册回调模式。</summary>
    public SwaggerContentSecurityPolicyOptions ContentSecurityPolicy { get; set; }

    /// <summary>
    /// UseSwagger 操作
    /// </summary>
    public Action<SwaggerOptions> UseSwaggerAction { get; set; }

    /// <summary>
    /// UseSwaggerUI 操作
    /// </summary>
    // ReSharper disable once InconsistentNaming
    public Action<SwaggerUIOptions> UseSwaggerUIAction { get; set; }

    /// <summary>
    /// AddSwaggerGen 操作
    /// </summary>
    public Action<SwaggerGenOptions> AddSwaggerGenAction { get; set; }

    /// <summary>
    /// 全局响应包装函数
    /// </summary>
    public Action<ActionModel, Type, bool> GlobalResponseWrapperAction { get; set; }

    /// <summary>
    /// Swagger选项配置
    /// </summary>
    internal SwaggerOptions SwaggerOptions { get; set; }

    /// <summary>
    /// SwaggerUI选项配置
    /// </summary>
    internal SwaggerUIOptions SwaggerUiOptions { get; set; }

    /// <summary>
    /// Swagger选项配置
    /// </summary>
    internal SwaggerGenOptions SwaggerGenOptions { get; set; }
}
