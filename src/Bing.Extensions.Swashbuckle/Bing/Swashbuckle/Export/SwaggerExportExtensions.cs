using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bing.Swashbuckle.Internals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle;

/// <summary>使用宿主已配置的 Swagger Provider 主动生成离线交付文件。</summary>
public static class SwaggerExportExtensions
{
    /// <summary>
    /// 在独立 DI 作用域内导出所选文档，返回绝对文件路径；所有文档生成成功后才开始写入。
    /// 不执行 HTTP PreSerializeFilters，也不启动 HTTP 监听。取消在每次生成和写入前检查；Provider 本身不接受取消令牌。
    /// </summary>
    public static async Task<IReadOnlyList<string>> ExportSwaggerAsync(this IServiceProvider services,
        Action<SwaggerExportOptions> configure, CancellationToken cancellationToken = default)
    {
        if (services == null) throw new ArgumentNullException(nameof(services));
        if (configure == null) throw new ArgumentNullException(nameof(configure));
        var options = new SwaggerExportOptions();
        configure(options);
        if (string.IsNullOrWhiteSpace(options.OutputDirectory)) throw new ArgumentException("Swagger export requires an output directory.", nameof(configure));
        if (options.Formats == 0 || (options.Formats & ~SwaggerExportFormat.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(options.Formats));
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetFullPath(options.OutputDirectory);
        await using var scope = new ExportScope(services.CreateScope());
        var scoped = scope.ServiceProvider;
        var names = (options.DocumentNames.Count == 0
            ? scoped.GetRequiredService<IOptions<SwaggerGeneratorOptions>>().Value.SwaggerDocs.Keys.AsEnumerable()
            : options.DocumentNames).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (names.Length == 0 || names.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Swagger export requires at least one non-empty document name.");
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
            throw new ArgumentException("Swagger document names must be distinct on case-insensitive filesystems.");
        var asyncProvider = scoped.GetService<IAsyncSwaggerProvider>();
        var syncProvider = asyncProvider == null ? scoped.GetRequiredService<ISwaggerProvider>() : null;
        var logger = scoped.GetService<ILoggerFactory>()?.CreateLogger("Bing.Swashbuckle.Export") ?? NullLogger.Instance;
        var outputs = new List<KeyValuePair<string, string>>();
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var generated = asyncProvider != null
                ? await asyncProvider.GetSwaggerAsync(name, options.Host, options.BasePath).ConfigureAwait(false)
                : syncProvider.GetSwagger(name, options.Host, options.BasePath);
            // 自定义 Provider 也可能返回共享实例；必须在转换和 Swagger 2 降级之前隔离。
            var document = LosslessOpenApiJson.ReadDocument(CachingSwaggerProvider.Serialize(generated));
            options.TransformDocument?.Invoke(name, document);
            if (options.SerializeAsV2)
            {
                PrepareSwagger2Security(document, name, logger);
                SwaggerSingleExamples.Apply(document, logger);
            }
            var json = Serialize(document, options.SerializeAsV2, yaml: false);
            // 固定前缀避免 Windows 设备名；转义斜线等字符，文档名不会成为目录路径。
            var fileName = "openapi-" + Uri.EscapeDataString(name);
            Add(SwaggerExportFormat.Json, ".json", () => json);
            Add(SwaggerExportFormat.Yaml, ".yaml", () => Serialize(document, options.SerializeAsV2, yaml: true));
            Add(SwaggerExportFormat.Markdown, ".md", () => SwaggerOfflineRenderer.Markdown(name, json));
            Add(SwaggerExportFormat.Html, ".html", () => SwaggerOfflineRenderer.Html(name, json));

            void Add(SwaggerExportFormat format, string extension, Func<string> render)
            {
                if ((options.Formats & format) != 0)
                    outputs.Add(new KeyValuePair<string, string>(Path.Combine(directory, fileName + extension), render()));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        foreach (var output in outputs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var writer = new StreamWriter(output.Key, false, new UTF8Encoding(false));
            await writer.WriteAsync(output.Value).ConfigureAwait(false);
        }
        return outputs.Select(output => output.Key).ToArray();
    }

    private static string Serialize(OpenApiDocument document, bool version2, bool yaml)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        IOpenApiWriter writer = yaml ? new OpenApiYamlWriter(text) : new OpenApiJsonWriter(text);
        if (version2) document.SerializeAsV2(writer); else document.SerializeAsV3(writer);
        return text.ToString();
    }

    private static void PrepareSwagger2Security(OpenApiDocument document, string documentName, ILogger logger)
    {
        if (document.Components?.SecuritySchemes == null) return;
        foreach (var entry in document.Components.SecuritySchemes)
        {
            var scheme = entry.Value;
            if (scheme.Type == SecuritySchemeType.Http && string.Equals(scheme.Scheme, "bearer", StringComparison.OrdinalIgnoreCase))
            {
                // Swagger 2 没有 HTTP Bearer 类型。保持实际 Header 语义，完整前缀由调用者提供。
                scheme.Type = SecuritySchemeType.ApiKey;
                scheme.In = ParameterLocation.Header;
                scheme.Name = "Authorization";
                scheme.Description = (scheme.Description == null ? "" : scheme.Description + "\n") + "Enter the complete Authorization header value: Bearer <token>.";
                scheme.Scheme = null;
                scheme.BearerFormat = null;
                logger.LogWarning("Swagger 2 export maps Bearer scheme {Scheme} in {Document} to an Authorization header API key; include the Bearer prefix.", entry.Key, documentName);
                continue;
            }
            var supported = scheme.Type == SecuritySchemeType.ApiKey && (scheme.In == ParameterLocation.Header || scheme.In == ParameterLocation.Query)
                || scheme.Type == SecuritySchemeType.Http && string.Equals(scheme.Scheme, "basic", StringComparison.OrdinalIgnoreCase);
            if (scheme.Type == SecuritySchemeType.Http && supported) scheme.Scheme = "basic";
            if (scheme.Type == SecuritySchemeType.OAuth2 && scheme.Flows != null)
                supported = new[] { scheme.Flows.Implicit, scheme.Flows.Password, scheme.Flows.ClientCredentials, scheme.Flows.AuthorizationCode }.Count(flow => flow != null) == 1;
            if (!supported)
                throw new InvalidOperationException($"Swagger 2 export cannot represent security scheme '{entry.Key}' in document '{documentName}'. Use TransformDocument to select a Swagger 2-compatible scheme/flow, or export OpenAPI 3.");
        }
    }

    // 旧 DI 没有 CreateAsyncScope 扩展；保留其同步释放，同时等待现代 DI 的异步释放。
    private sealed class ExportScope : IAsyncDisposable
    {
        private readonly IServiceScope _scope;
        public ExportScope(IServiceScope scope) => _scope = scope;
        public IServiceProvider ServiceProvider => _scope.ServiceProvider;
        public ValueTask DisposeAsync()
        {
            if (_scope is IAsyncDisposable asyncScope) return asyncScope.DisposeAsync();
            _scope.Dispose();
            return default;
        }
    }
}
