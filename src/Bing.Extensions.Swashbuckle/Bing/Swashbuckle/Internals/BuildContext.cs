using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Core.Groups;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Swashbuckle.AspNetCore.SwaggerGen;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Bing.Swashbuckle.Internals;

/// <summary>
/// 构建上下文
/// </summary>
internal class BuildContext
{
    /// <summary>
    /// 对象锁
    /// </summary>
    private readonly object Lock = new object();

    internal SwaggerGenerationSettings GenerationSettings { get; set; }

    internal void ApplyPipelineConfiguration(Action<SwaggerExOptions> configure)
    {
        var caching = ExOptions.EnableCached;
        configure?.Invoke(ExOptions);
        if (caching != ExOptions.EnableCached)
            throw new InvalidOperationException("Configure EnableCached in AddSwaggerEx, before building the service provider.");
        if (GenerationSettings != null && !GenerationSettings.Matches(ExOptions))
            throw new InvalidOperationException("Swagger generation options have already been resolved. Move document generation configuration to AddSwaggerEx before resolving ISwaggerProvider; UseSwaggerEx can still configure the UI and middleware.");
    }

    /// <summary>
    /// Swagger扩展选项配置
    /// </summary>
    public SwaggerExOptions ExOptions { get; set; } = new SwaggerExOptions();

    /// <summary>
    /// 服务提供程序
    /// </summary>
    public IServiceProvider ServiceProvider { get; set; }

    /// <summary>
    /// 对象
    /// </summary>
    /// <param name="key">键</param>
    public object this[string key]
    {
        get => Items[key];
        set => Items[key] = value;
    }

    /// <summary>
    /// 对象字典
    /// </summary>
    public IDictionary<string, object> Items { get; set; } = new Dictionary<string, object>();

    /// <summary>
    /// 获取对象
    /// </summary>
    /// <typeparam name="TItem">类型</typeparam>
    /// <param name="key">键</param>
    public TItem GetItem<TItem>(string key) => (TItem)Items[key];

    /// <summary>
    /// 设置对象
    /// </summary>
    /// <param name="key">键</param>
    /// <param name="item">项</param>
    public void SetItem(string key, object item) => Items[key] = item;

    /// <summary>
    /// 实例
    /// </summary>
    public BuildContext(SwaggerExOptions options, IServiceProvider services)
    {
        ExOptions = options;
        ServiceProvider = services;
    }

    /// <summary>
    /// 构建
    /// </summary>
    public void Build(SwaggerGenOptions options) => BuildApiDoc(options);

    /// <summary>
    /// 构建API文档
    /// </summary>
    private void BuildApiDoc(SwaggerGenOptions options)
    {
        lock (Lock)
        {
            Debug.WriteLine("BuildApiDoc");
            var apiGroupContext = this.GetApiGroupContext();
            BuildSwaggerDoc(apiGroupContext, options);
            BuildDocInclusionPredicate(apiGroupContext, options);
        }
    }

    /// <summary>
    /// 构建SwaggerDoc
    /// </summary>
    /// <param name="context">API分组上下文</param>
    /// <param name="options">文档生成配置</param>
    private void BuildSwaggerDoc(ApiGroupContext context, SwaggerGenOptions options)
    {
        foreach (var info in context.GetInfos())
        {
            // 锁住对象，防止多线程
            lock (Lock)
            {
                Debug.WriteLine($"Build Swagger Document Key: {info.Key}");
                options.SwaggerGeneratorOptions.SwaggerDocs[info.Key] = info.Value;
            }
        }
    }

    /// <summary>
    /// 构建Swagger入口点
    /// </summary>
    /// <param name="options">UI 配置</param>
    /// <param name="generatorOptions">独立生成的文档配置</param>
    public void BuildSwaggerEndpoint(SwaggerUIOptions options, SwaggerGenOptions generatorOptions)
    {
        if (options.ConfigObject.Urls != null && options.ConfigObject.Urls.Any()) return;
        lock (Lock)
        {
            var context = this.GetApiGroupContext();
            var endpoints = context.GetEndpoints();
            foreach (var document in generatorOptions.SwaggerGeneratorOptions.SwaggerDocs)
            {
                if (!endpoints.Values.Contains(document.Key + "/swagger.json"))
                    endpoints[document.Key] = document.Key + "/swagger.json";
            }
            var route = ExOptions.SwaggerOptions?.RouteTemplate ?? new global::Swashbuckle.AspNetCore.Swagger.SwaggerOptions().RouteTemplate;
            var documentRoute = new SwaggerDocumentRoute(route, ServiceProvider.GetRequiredService<IInlineConstraintResolver>());
            var parent = string.Concat(Enumerable.Repeat("../", options.RoutePrefix.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Length));
            foreach (var endpoint in endpoints)
            {
                var documentName = endpoint.Value.Substring(0, endpoint.Value.Length - "/swagger.json".Length);
                var url = documentRoute.CreateDocumentPath(documentName);
                options.SwaggerEndpoint(parent + url.TrimStart('/'), endpoint.Key);
            }
        }
    }

    /// <summary>
    /// 构建Swagger入口选择
    /// </summary>
    /// <param name="context">API分组上下文</param>
    /// <param name="options">文档生成配置</param>
    private void BuildDocInclusionPredicate(ApiGroupContext context, SwaggerGenOptions options)
    {
        BuildDocInclusionPredicateByApiGroup(options);
        BuildDocInclusionPredicateByApiVersion(options);
        BuildDocInclusionPredicateByApiVersionWithGroup(options);
    }

    /// <summary>
    /// 构建Swagger文档入口选择 - 根据分组
    /// </summary>
    private void BuildDocInclusionPredicateByApiGroup(SwaggerGenOptions options)
    {
        if (ExOptions.EnableApiVersion)
            return;
        if (!ExOptions.EnableApiGroup())
            return;
        options.DocInclusionPredicate((docName, apiDescription) =>
        {
            if (docName == "NoGroup")
            {
                if (ExistsApiGroupAttribute(apiDescription.ActionDescriptor))
                    return false;
                return string.IsNullOrWhiteSpace(apiDescription.GroupName);
            }

            foreach (var obj in apiDescription.ActionDescriptor.EndpointMetadata)
            {
                if (!(obj is SwaggerApiGroupAttribute swaggerApiGroup))
                    continue;
                if (swaggerApiGroup.GroupName == docName)
                    return true;
            }
            return false;
        });
    }

    /// <summary>
    /// 构建Swagger文档入口选择 - 根据API版本
    /// </summary>
    private void BuildDocInclusionPredicateByApiVersion(SwaggerGenOptions options)
    {
        if (ExOptions.EnableApiGroup())
            return;
        if (!ExOptions.EnableApiVersion)
            return;
        options.DocInclusionPredicate((docName, apiDescription) => docName == apiDescription.GroupName);
    }

    /// <summary>
    /// 构建Swagger文档入口选择 - 根据API版本以及分组
    /// </summary>
    private void BuildDocInclusionPredicateByApiVersionWithGroup(SwaggerGenOptions options)
    {
        if (!ExOptions.EnableApiGroup())
            return;
        if (!ExOptions.EnableApiVersion)
            return;
        options.DocInclusionPredicate((docName, apiDescription) =>
        {
            // 无分组处理
            if (docName.StartsWith("NoGroup"))
            {
                if (ExistsApiGroupAttribute(apiDescription.ActionDescriptor))
                    return false;
                if (docName == $"NoGroup{apiDescription.GroupName}")
                    return true;
                return false;
            }
            // 有分组处理

            foreach (var obj in apiDescription.ActionDescriptor.EndpointMetadata)
            {
                if (!(obj is SwaggerApiGroupAttribute swaggerApiGroup))
                    continue;
                if ($"{swaggerApiGroup.GroupName}{apiDescription.GroupName}" == docName)
                    return true;
            }

            return false;
        });
    }

    /// <summary>
    /// 是否存在Api分组特性
    /// </summary>
    /// <param name="actionDescriptor">操作描述器</param>
    private bool ExistsApiGroupAttribute(ActionDescriptor actionDescriptor) => actionDescriptor.EndpointMetadata.OfType<SwaggerApiGroupAttribute>().Any();
}
