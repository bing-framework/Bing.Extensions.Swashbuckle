using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Examples;

/// <summary>启用 Swagger 示例的生成扩展。</summary>
public static class SwaggerExamplesSwaggerGenExtensions
{
    /// <summary>启用请求和响应示例文档生成。</summary>
    public static void EnableExamples(
        this SwaggerGenOptions options,
        Action<SwaggerExamplesOptions> configure = null)
    {
        if (options == null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        var examplesOptions = new SwaggerExamplesOptions();
        configure?.Invoke(examplesOptions);
        examplesOptions = examplesOptions.CloneAndValidate();

        options.DocumentFilterDescriptors.RemoveAll(descriptor => descriptor.Type == typeof(SwaggerExamplesDocumentFilter));
        options.DocumentFilter<SwaggerExamplesDocumentFilter>(examplesOptions);
    }
}
