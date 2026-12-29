using System;
using System.Linq;
using Bing.Swashbuckle.Controllers;
using Bing.Swashbuckle.Core.Authorization;
using Bing.Swashbuckle.Internals;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Swashbuckle.AspNetCore.SwaggerGen;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Bing.Swashbuckle;

/// <summary>Swagger 应用管道扩展。</summary>
public static class SwaggerBuilderExtensions
{
    /// <summary>启用 Swagger 文档、界面及可选的独立登录保护。</summary>
    public static IApplicationBuilder UseSwaggerEx(this IApplicationBuilder app, Action<SwaggerExOptions> setupAction = null)
    {
        var context = app.ApplicationServices.GetRequiredService<BuildContext>();
        context.ApplyPipelineConfiguration(setupAction);
        // Minimal API 的 Map* 通常位于 UseSwaggerEx 之后；到管道构建时再读取 Explorer。
        app.Use(next =>
        {
            var branch = app.New();
            ConfigurePipeline(branch, context);
            branch.Run(next);
            return branch.Build();
        });
        return app;
    }

    private static void ConfigurePipeline(IApplicationBuilder app, BuildContext context)
    {
        var options = context.ExOptions;
        var swagger = new SwaggerOptions();
        options.InitSwaggerOptions(swagger);
#if NET8_0_OR_GREATER
        if (swagger.OpenApiVersion == Microsoft.OpenApi.OpenApiSpecVersion.OpenApi2_0)
#else
        if (swagger.SerializeAsV2)
#endif
        {
            var logs = app.ApplicationServices.GetRequiredService<ILoggerFactory>();
            var examples = logs.CreateLogger("Bing.Swashbuckle.Examples");
            var security = logs.CreateLogger("Bing.Swashbuckle.Security");
            swagger.PreSerializeFilters.Insert(0, (document, _) => SwaggerSingleExamples.Apply(document, examples));
            // 宿主可先通过自己的过滤器为 Swagger 2 选择兼容方案。
            swagger.PreSerializeFilters.Add((document, request) =>
                Swagger2Security.Apply(document, request.Path.Value, security));
        }
        var ui = new SwaggerUIOptions();
        var defaultIndex = ui.IndexStream;
        options.InitSwaggerUiOptions(ui);
        // 上游默认模板缺少移动视口。自定义模板、CSP 页面和宿主声明的视口保持原样。
        if (options.ContentSecurityPolicy == null && ui.IndexStream == defaultIndex &&
            (ui.HeadContent ?? "").IndexOf("viewport", System.StringComparison.OrdinalIgnoreCase) < 0)
            ui.HeadContent += "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">";
        ui.RoutePrefix = (ui.RoutePrefix ?? string.Empty).Trim('/');
        context.BuildSwaggerEndpoint(ui, app.ApplicationServices.GetRequiredService<IOptions<SwaggerGenOptions>>().Value);
        // 在自动分组生成后追加本地聚合入口，避免 SwaggerEndpoint 抑制自动发现。
        if (options.AggregatedDocuments.Count > 0)
        {
            var parent = string.Concat(Enumerable.Repeat("../", ui.RoutePrefix.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Length));
            foreach (var doc in options.AggregatedDocuments)
                ui.SwaggerEndpoint(parent + doc.Path.Substring(1), doc.Name);
        }
        if (options.DefaultDocumentName != null && ui.ConfigObject.Urls != null)
            ui.ConfigObject.Urls = ui.ConfigObject.Urls.OrderByDescending(doc => doc.Name == options.DefaultDocumentName).ToArray();
        if (options.ScalarUI != null || options.Knife4jUI != null)
        {
            var scalar = options.ScalarUI == null ? "" : " data-scalar";
            var knife = options.Knife4jUI == null ? "" : " data-knife4j";
            ui.HeadContent += $"<script defer src='resources?name=ui-navigation.js'{scalar}{knife}></script>" +
                "<link rel='stylesheet' href='resources?name=ui-navigation.css'>";
        }
        if (options.EnableAuthorization()) app.UseMiddleware<SwaggerAuthorizeMiddleware>();
        if (options.ContentSecurityPolicy != null) SwaggerCspUI.Use(app, options, ui);
        var resourcePath = "/" + (ui.RoutePrefix.Length == 0 ? "" : ui.RoutePrefix + "/") + "resources";
        app.Use(async (http, next) =>
        {
            var isResource = http.Request.Path.Equals(new PathString(resourcePath));
            var isLanguage = http.Request.Path.Equals(new PathString(resourcePath + "/getLanguage"));
            if (!isResource && !isLanguage) { await next(); return; }
            if (!HttpMethods.IsGet(http.Request.Method)) { http.Response.StatusCode = 405; return; }
            var controller = new ResourcesController();
            var result = isLanguage
                ? await controller.GetLanguageAsync(http.Request.Query["name"])
                : await controller.GetAsync(http.Request.Query["name"]);
            http.Response.StatusCode = result.StatusCode ?? 200;
            http.Response.ContentType = result.ContentType;
            await http.Response.WriteAsync(result.Content ?? string.Empty);
        });
        options.ScalarUI?.Invoke(app);
        options.Knife4jUI?.Invoke(app);
        app.UseSwagger(swagger);
#if NETCOREAPP3_1 || NET5_0
        LegacySwaggerUI.Use(app, ui);
#else
        app.UseSwaggerUI(ui);
#endif
    }
}
