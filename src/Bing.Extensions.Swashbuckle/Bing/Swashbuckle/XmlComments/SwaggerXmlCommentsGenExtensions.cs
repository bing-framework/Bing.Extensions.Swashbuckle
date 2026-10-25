using System;
using Bing.Swashbuckle.XmlComments;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle;

/// <summary>Swagger XML 注释注册扩展。</summary>
public static class SwaggerXmlCommentsGenExtensions
{
    /// <summary>合并指定程序集的相邻 XML 文件和显式文件，并注册 Swashbuckle XML 注释过滤器。</summary>
    /// <param name="options">Swagger 生成配置。</param>
    /// <param name="configure">程序集、XML 路径及继承注释配置。</param>
    public static SwaggerGenOptions IncludeXmlCommentsFromAssemblies(
        this SwaggerGenOptions options,
        Action<SwaggerXmlCommentsOptions> configure)
    {
        if (options == null)
            throw new ArgumentNullException(nameof(options));
        if (configure == null)
            throw new ArgumentNullException(nameof(configure));

        var xmlOptions = new SwaggerXmlCommentsOptions();
        configure(xmlOptions);
        var snapshot = xmlOptions.Snapshot();

        options.IncludeXmlComments(
            () => XmlCommentsDocumentBuilder.CreateXPathDocument(snapshot),
            snapshot.IncludeControllerComments);
        return options;
    }
}
